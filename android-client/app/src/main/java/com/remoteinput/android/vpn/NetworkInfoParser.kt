package com.remoteinput.android.vpn

import org.json.JSONArray
import org.json.JSONObject

data class PeerNodeSummary(
    val hostname: String,
    val ipv4: String,
    val cost: Int,
) {
    val isDirectP2p: Boolean
        get() = cost == 1
}

data class EasyTierRuntimeSnapshot(
    val instanceName: String,
    val running: Boolean,
    val errorMsg: String?,
    val devName: String,
    val localIpv4: String?,
    val prefixLength: Int,
    val peers: List<PeerNodeSummary>,
    val publicServerCount: Int,
    val activeConnectionCount: Int,
    val routes: List<Pair<String, Int>>,
    val events: List<String>,
) {
    val virtualIpv4Cidr: String?
        get() = localIpv4?.let { "$it/$prefixLength" }

    val hasRelayOrPeerConnection: Boolean
        get() = publicServerCount > 0 || activeConnectionCount > 0 || peers.isNotEmpty()
}

/**
 * Parses `EasyTierJNI.collectNetworkInfos(...)` protobuf-JSON (`NetworkInstanceRunningInfoMap`)
 * supporting both `snake_case` (pbjson canonical) and `camelCase` field names, extracting virtual IPv4,
 * mesh peer nodes, public relay servers, active tunnel connections, core events, and safe VPN TUN routes.
 */
object NetworkInfoParser {

    fun parse(jsonText: String?, instanceName: String): EasyTierRuntimeSnapshot? {
        if (jsonText.isNullOrBlank()) return null
        return try {
            val root = JSONObject(jsonText)
            val mapObj = root.optJSONObject("map") ?: root
            val infoObj = mapObj.optJSONObject(instanceName) ?: run {
                val keys = mapObj.keys()
                if (keys.hasNext()) mapObj.optJSONObject(keys.next()) else null
            } ?: return null

            val running = infoObj.optBoolean("running", false)
            val errorMsg = optStringCompat(infoObj, "error_msg", "errorMsg")
                .trim()
                .takeIf { it.isNotEmpty() }
            val devName = optStringCompat(infoObj, "dev_name", "devName").trim()

            val myNode = optObjectCompat(infoObj, "my_node_info", "myNodeInfo")
            val virtualIpv4Obj = optObjectCompat(myNode, "virtual_ipv4", "virtualIpv4")
            val localInet = parseIpv4Inet(virtualIpv4Obj)
            val localIp = localInet?.first
            val prefixLen = localInet?.second ?: 24

            val peers = mutableListOf<PeerNodeSummary>()
            val seenPeerIps = HashSet<String>()
            val routeSet = LinkedHashSet<Pair<String, Int>>()
            var publicServerCount = 0

            // Always include our virtual mesh subnet (e.g. 10.126.126.0/24).
            if (localIp != null) {
                computeSubnetNetwork(localIp, prefixLen)?.let { net ->
                    routeSet.add(net to prefixLen)
                }
            }

            // Collect routes from `routes`, falling back to `peer_route_pairs[].route` if `routes` is empty.
            val routeObjects = mutableListOf<JSONObject>()
            val routesArr = infoObj.optJSONArray("routes")
            if (routesArr != null && routesArr.length() > 0) {
                for (i in 0 until routesArr.length()) {
                    routesArr.optJSONObject(i)?.let { routeObjects.add(it) }
                }
            } else {
                val pairsArr = optArrayCompat(infoObj, "peer_route_pairs", "peerRoutePairs")
                if (pairsArr != null) {
                    for (i in 0 until pairsArr.length()) {
                        pairsArr.optJSONObject(i)?.optJSONObject("route")?.let { routeObjects.add(it) }
                    }
                }
            }

            for (r in routeObjects) {
                val host = r.optString("hostname", "").trim()
                val cost = r.optInt("cost", 0)
                val featureFlag = optObjectCompat(r, "feature_flag", "featureFlag")
                val isPublicServer = optBoolCompat(featureFlag, "is_public_server", "isPublicServer")
                val peerInet = parseIpv4Inet(optObjectCompat(r, "ipv4_addr", "ipv4Addr"))

                if (isPublicServer || peerInet == null) {
                    publicServerCount++
                } else {
                    val (peerIp, _) = peerInet
                    if (peerIp != localIp && seenPeerIps.add(peerIp)) {
                        peers.add(
                            PeerNodeSummary(
                                hostname = host.ifEmpty { peerIp },
                                ipv4 = peerIp,
                                cost = cost,
                            )
                        )
                        if (localIp == null || !isIpInSubnet(peerIp, localIp, prefixLen)) {
                            routeSet.add(peerIp to 32)
                        }
                    }
                }

                // Include safe proxy CIDRs announced by peers (never 0.0.0.0/0 or reserved ranges).
                val proxyArr = optArrayCompat(r, "proxy_cidrs", "proxyCidrs")
                if (proxyArr != null) {
                    for (j in 0 until proxyArr.length()) {
                        val rawCidr = proxyArr.optString(j, "").trim()
                        val targetCidr = if (rawCidr.contains("->")) {
                            rawCidr.substringAfter("->").trim()
                        } else {
                            rawCidr
                        }
                        parseSafeProxyCidr(targetCidr)?.let { routeSet.add(it) }
                    }
                }
            }

            // Count active non-closed tunnel connections from `peers[].conns`.
            var activeConnCount = 0
            val peersArr = infoObj.optJSONArray("peers")
            if (peersArr != null) {
                for (i in 0 until peersArr.length()) {
                    val pObj = peersArr.optJSONObject(i) ?: continue
                    val conns = pObj.optJSONArray("conns") ?: continue
                    for (j in 0 until conns.length()) {
                        val conn = conns.optJSONObject(j) ?: continue
                        val closed = optBoolCompat(conn, "is_closed", "isClosed")
                        if (!closed) activeConnCount++
                    }
                }
            }

            // Extract EasyTier core runtime event journal (`events: repeated string`).
            val events = mutableListOf<String>()
            val eventsArr = infoObj.optJSONArray("events")
            if (eventsArr != null) {
                for (i in 0 until eventsArr.length()) {
                    val rawEvent = eventsArr.optString(i, "").trim()
                    if (rawEvent.isNotEmpty()) {
                        events.add(rawEvent)
                    }
                }
            }

            EasyTierRuntimeSnapshot(
                instanceName = instanceName,
                running = running,
                errorMsg = errorMsg,
                devName = devName,
                localIpv4 = localIp,
                prefixLength = prefixLen,
                peers = peers,
                publicServerCount = publicServerCount,
                activeConnectionCount = activeConnCount,
                routes = routeSet.toList(),
                events = events,
            )
        } catch (_: Exception) {
            null
        }
    }

    /**
     * Converts a raw EasyTier event JSON string (e.g. `{"time":"...","event":{"ConnectError":[...]}}`)
     * into a compact human-readable Chinese/technical summary line for the diagnostic log viewer.
     */
    fun formatCoreEvent(rawEvent: String): String {
        val trimmed = rawEvent.trim()
        if (!trimmed.startsWith("{")) return trimmed.take(180)
        return try {
            val obj = JSONObject(trimmed)
            val ev = obj.opt("event")
            when (ev) {
                is JSONObject -> {
                    val keys = ev.keys()
                    if (!keys.hasNext()) return trimmed.take(160)
                    val kind = keys.next()
                    val payload = ev.opt(kind)
                    when (kind) {
                        "Connecting" -> "正在连接节点: ${payload?.toString()?.trim('"')}"
                        "ConnectError" -> "节点连接失败: ${formatPayloadCompact(payload)}"
                        "PeerConnAdded" -> "隧道已建立: ${formatPayloadCompact(payload)}"
                        "PeerAdded" -> "发现节点: ${formatPayloadCompact(payload)}"
                        "PeerRemoved" -> "节点离线: ${formatPayloadCompact(payload)}"
                        "DhcpIpv4Changed" -> "DHCP 分配虚拟 IP: ${formatPayloadCompact(payload)}"
                        "DhcpIpv4Conflicted" -> "DHCP IP 冲突重新分配: ${formatPayloadCompact(payload)}"
                        "TunDeviceReady" -> "TUN 网卡就绪: ${formatPayloadCompact(payload)}"
                        "TunDeviceError" -> "TUN 网卡错误: ${formatPayloadCompact(payload)}"
                        "ListenerAddFailed" -> "本地监听失败: ${formatPayloadCompact(payload)}"
                        else -> "$kind: ${formatPayloadCompact(payload)}"
                    }
                }
                is String -> ev
                else -> trimmed.take(160)
            }
        } catch (_: Exception) {
            trimmed.take(160)
        }
    }

    private fun formatPayloadCompact(payload: Any?): String {
        val text = payload?.toString().orEmpty()
        return if (text.length > 140) text.take(140) + "…" else text
    }

    internal fun parseIpv4Inet(obj: JSONObject?): Pair<String, Int>? {
        if (obj == null) return null
        val addrObj = obj.optJSONObject("address") ?: return null
        val rawVal = addrObj.opt("addr") ?: return null
        val rawAddr = when (rawVal) {
            is Number -> rawVal.toLong()
            is String -> rawVal.trim().toLongOrNull() ?: return null
            else -> return null
        }
        if (rawAddr == 0L) return null
        val prefixLen = optIntCompat(obj, "network_length", "networkLength", 24).coerceIn(8, 32)
        return uint32ToIpv4(rawAddr) to prefixLen
    }

    fun uint32ToIpv4(addr: Long): String {
        val a = (addr shr 24) and 0xFF
        val b = (addr shr 16) and 0xFF
        val c = (addr shr 8) and 0xFF
        val d = addr and 0xFF
        return "$a.$b.$c.$d"
    }

    fun ipv4ToUint32(ip: String): Long? {
        val parts = ip.trim().split('.')
        if (parts.size != 4) return null
        var acc = 0L
        for (part in parts) {
            val v = part.toIntOrNull() ?: return null
            if (v !in 0..255) return null
            acc = (acc shl 8) or v.toLong()
        }
        return acc
    }

    fun computeSubnetNetwork(ip: String, prefixLen: Int): String? {
        val ipVal = ipv4ToUint32(ip) ?: return null
        if (prefixLen !in 0..32) return null
        val mask = if (prefixLen == 0) 0L else (0xFFFFFFFFL shl (32 - prefixLen)) and 0xFFFFFFFFL
        return uint32ToIpv4(ipVal and mask)
    }

    fun isIpInSubnet(ip: String, subnetIp: String, prefixLen: Int): Boolean {
        val a = computeSubnetNetwork(ip, prefixLen) ?: return false
        val b = computeSubnetNetwork(subnetIp, prefixLen) ?: return false
        return a == b
    }

    internal fun parseSafeProxyCidr(cidr: String): Pair<String, Int>? {
        val slash = cidr.indexOf('/')
        if (slash <= 0 || slash + 1 >= cidr.length) return null
        val ipPart = cidr.substring(0, slash).trim()
        val prefix = cidr.substring(slash + 1).trim().toIntOrNull() ?: return null
        if (prefix !in 8..32) return null
        val ipVal = ipv4ToUint32(ipPart) ?: return null
        val mask = (0xFFFFFFFFL shl (32 - prefix)) and 0xFFFFFFFFL
        val netStart = ipVal and mask
        val hostMask = if (prefix == 32) 0L else (1L shl (32 - prefix)) - 1L
        val netEnd = netStart or hostMask

        val reserved = listOf(
            0x00000000L to 0x00FFFFFFL, // 0.0.0.0/8
            0x7F000000L to 0x7FFFFFFFL, // 127.0.0.0/8
            0xA9FE0000L to 0xA9FEFFFFL, // 169.254.0.0/16
            0xE0000000L to 0xFFFFFFFFL, // multicast & reserved
        )
        for ((rStart, rEnd) in reserved) {
            if (netStart <= rEnd && rStart <= netEnd) return null
        }
        return uint32ToIpv4(netStart) to prefix
    }

    private fun optObjectCompat(parent: JSONObject?, snake: String, camel: String): JSONObject? {
        if (parent == null) return null
        return parent.optJSONObject(snake) ?: parent.optJSONObject(camel)
    }

    private fun optArrayCompat(parent: JSONObject?, snake: String, camel: String): JSONArray? {
        if (parent == null) return null
        return parent.optJSONArray(snake) ?: parent.optJSONArray(camel)
    }

    private fun optStringCompat(parent: JSONObject?, snake: String, camel: String): String {
        if (parent == null) return ""
        val s = parent.optString(snake, "")
        return if (s.isNotEmpty()) s else parent.optString(camel, "")
    }

    private fun optBoolCompat(parent: JSONObject?, snake: String, camel: String): Boolean {
        if (parent == null) return false
        return parent.optBoolean(snake, false) || parent.optBoolean(camel, false)
    }

    private fun optIntCompat(parent: JSONObject?, snake: String, camel: String, defaultVal: Int): Int {
        if (parent == null) return defaultVal
        return when {
            parent.has(snake) -> parent.optInt(snake, defaultVal)
            parent.has(camel) -> parent.optInt(camel, defaultVal)
            else -> defaultVal
        }
    }
}
