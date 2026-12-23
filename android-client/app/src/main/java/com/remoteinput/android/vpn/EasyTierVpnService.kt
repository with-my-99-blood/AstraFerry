package com.remoteinput.android.vpn

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.easytier.jni.EasyTierJNI
import com.remoteinput.android.MainActivity
import com.remoteinput.android.R
import com.remoteinput.android.model.AppConfig
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.cancel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.UnknownHostException

/**
 * Foreground Android VpnService integrating EasyTier v2.6.4 (`libeasytier_android_jni.so`).
 *
 * Lifecycle:
 * 1. Pre-flight DNS/TCP reachability check on configured peer URIs (detects dead/NXDOMAIN hosts immediately).
 * 2. Validate TOML via `EasyTierJNI.parseConfig` and start core via `EasyTierJNI.runNetworkInstance`.
 * 3. Poll `EasyTierJNI.collectNetworkInfos(16)`, stream native EasyTier core `events` to diagnostics,
 *    and wait for DHCP to assign virtual IPv4 (requires at least one reachable peer/relay route).
 * 4. Build `VpnService.Builder` routing ONLY the mesh virtual subnet + safe peer routes (never `0.0.0.0/0`
 *    and intentionally NOT disallowing our own package so our built-in WebView/WebRTC reaches the PC over TUN
 *    while EasyTier's own TCP/UDP/STUN traffic goes over Wi-Fi/5G without looping).
 * 5. Attach TUN fd via `EasyTierJNI.setTunFd(instanceName, fd)` and hot-swap atomically if routes/IP change.
 */
class EasyTierVpnService : VpnService() {

    private data class PeerProbeResult(
        val uri: String,
        val host: String,
        val dnsOk: Boolean,
        val tcpTested: Boolean,
        val tcpOk: Boolean,
        val latencyMs: Long,
        val detail: String,
    )

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val lifecycleMutex = Mutex()
    private val fdLock = Any()

    private var runnerJob: Job? = null
    private var vpnInterface: ParcelFileDescriptor? = null
    private var appliedSignature: String? = null
    private var activeInstanceName: String? = null

    @Volatile
    private var stopping = false

    override fun onCreate() {
        super.onCreate()
        createNotificationChannel()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP -> {
                safeStartForeground(buildNotification("正在断开 EasyTier 组网…"))
                stopMeshAndSelf("已断开组网")
                return START_NOT_STICKY
            }
            ACTION_START -> {
                val networkName = intent.getStringExtra(EXTRA_NETWORK_NAME).orEmpty().trim()
                val networkSecret = intent.getStringExtra(EXTRA_NETWORK_SECRET).orEmpty().trim()
                val peerRaw = intent.getStringExtra(EXTRA_PEER).orEmpty().trim()
                val instanceId = intent.getStringExtra(EXTRA_INSTANCE_ID).orEmpty().trim()

                if (networkName.isEmpty() || networkSecret.isEmpty()) {
                    safeStartForeground(buildNotification("缺少组网参数"))
                    failAndStop("网络名和网络密钥不能为空")
                    return START_NOT_STICKY
                }

                stopping = false
                safeStartForeground(buildNotification("正在连接组网: $networkName"))
                startMesh(networkName, networkSecret, peerRaw, instanceId)
                return START_STICKY
            }
            else -> {
                val cur = VpnStateStore.status.value
                if (cur.phase == VpnPhase.CONNECTED && cur.tunAttached) {
                    safeStartForeground(buildNotification("已组网 (${cur.virtualIpv4 ?: cur.networkName})"))
                    return START_STICKY
                }
                safeStartForeground(buildNotification("远程互联组网服务"))
                stopSelf()
                return START_NOT_STICKY
            }
        }
    }

    private fun startMesh(
        networkName: String,
        networkSecret: String,
        peerRaw: String,
        instanceId: String,
    ) {
        runnerJob?.cancel()
        runnerJob = scope.launch {
            val peers = EasyTierTomlBuilder.parsePeers(peerRaw)
            val badPeer = EasyTierTomlBuilder.validatePeers(peers)
            if (badPeer != null) {
                failAndStop("公共节点格式无效: $badPeer")
                return@launch
            }
            val effectivePeers = peers.ifEmpty { EasyTierTomlBuilder.parsePeers(AppConfig.DEFAULT_PEER) }

            lifecycleMutex.withLock {
                if (stopping || !isActive) return@withLock

                closeTunOnly()
                runCatching { EasyTierJNI.stopAllInstances() }

                activeInstanceName = networkName
                VpnStateStore.set(
                    VpnStatus(
                        phase = VpnPhase.STARTING_CORE,
                        networkName = networkName,
                        networkSecretHash = networkSecret.hashCode(),
                        peerRaw = peerRaw,
                        statusMessage = "正在检测公共节点连通性…",
                    )
                )

                // Fast parallel DNS/TCP reachability check to give instant, actionable feedback.
                val probeResults = probePeers(effectivePeers)
                for (r in probeResults) {
                    VpnStateStore.appendLog("节点探测 ${r.uri}: ${r.detail}")
                }
                val allRetiredDead = probeResults.isNotEmpty() && probeResults.all {
                    !it.dnsOk && it.host.lowercase() in AppConfig.RETIRED_PUBLIC_HOSTS
                }
                if (allRetiredDead) {
                    failAndStop(
                        "公共节点 ${probeResults.first().host} 已被官方下线（DNS 无法解析）。" +
                            "请点击界面上的「切换可用公共节点」更换为可用节点（如 tcp://183.230.36.171:11010），并确保电脑端 EasyTier 也填写相同节点。"
                    )
                    return@withLock
                }
                val anyDnsOk = probeResults.any { it.dnsOk }
                if (!anyDnsOk && probeResults.isNotEmpty()) {
                    failAndStop(
                        "公共节点域名无法解析（${probeResults.joinToString(", ") { it.host }}）。请检查手机网络或点「切换可用公共节点」换用直连 IP 节点。"
                    )
                    return@withLock
                }
                if (probeResults.all { it.tcpTested && !it.tcpOk }) {
                    VpnStateStore.appendLog("警告: 所有 TCP 公共节点探测超时，仍尝试由 EasyTier 核心重连…")
                }

                VpnStateStore.update { it.copy(statusMessage = "正在启动 EasyTier 核心…") }

                val listenPort = pickAvailablePort(DEFAULT_LISTEN_PORT)
                val deviceHost = EasyTierTomlBuilder.sanitizeHostname("${Build.BRAND}-${Build.MODEL}")
                val toml = EasyTierTomlBuilder.build(
                    networkName = networkName,
                    networkSecret = networkSecret,
                    peers = effectivePeers,
                    instanceId = instanceId,
                    hostname = deviceHost,
                    listenPort = listenPort,
                )

                VpnStateStore.appendLog("启动 EasyTier: net=$networkName, peers=${effectivePeers.joinToString(",")}, port=$listenPort")

                try {
                    val parseRc = EasyTierJNI.parseConfig(toml)
                    if (parseRc != 0) {
                        val err = EasyTierJNI.getLastError() ?: "parseConfig 返回 $parseRc"
                        failAndStop("EasyTier 配置校验失败: $err")
                        return@withLock
                    }

                    val runRc = EasyTierJNI.runNetworkInstance(toml)
                    if (runRc != 0) {
                        val err = EasyTierJNI.getLastError() ?: "runNetworkInstance 返回 $runRc"
                        failAndStop("启动 EasyTier 核心失败: $err")
                        return@withLock
                    }
                } catch (t: Throwable) {
                    if (t is CancellationException) throw t
                    Log.e(TAG, "EasyTier JNI startup failed", t)
                    failAndStop("EasyTier 核心异常: ${t.message ?: t.javaClass.simpleName}")
                    return@withLock
                }

                VpnStateStore.update {
                    it.copy(
                        phase = VpnPhase.WAITING_VIRTUAL_IP,
                        statusMessage = "核心已启动，正在连接公共节点并等待 DHCP 分配虚拟 IP…",
                    )
                }
                VpnStateStore.appendLog("EasyTier 核心启动成功，等待连接节点并分配虚拟 IP…")
            }

            pollLoop(networkName)
        }
    }

    private suspend fun probePeers(peers: List<String>): List<PeerProbeResult> = coroutineScope {
        peers.map { uri ->
            async(Dispatchers.IO) {
                val scheme = uri.substringBefore("://", "").lowercase()
                val authority = uri.substringAfter("://", "").substringBefore('/').trim()
                val host = AppConfig.extractPeerHost(uri).orEmpty()
                val port = authority.substringAfterLast(':', "").toIntOrNull() ?: 11010
                val startMs = System.currentTimeMillis()
                try {
                    val addr = InetAddress.getByName(host)
                    if (scheme == "tcp" || scheme == "ws" || scheme == "wss") {
                        try {
                            Socket().use { sock ->
                                sock.connect(InetSocketAddress(addr, port), PEER_PROBE_TIMEOUT_MS)
                            }
                            val ms = System.currentTimeMillis() - startMs
                            PeerProbeResult(uri, host, dnsOk = true, tcpTested = true, tcpOk = true, latencyMs = ms, detail = "连通 (${addr.hostAddress}, ${ms}ms)")
                        } catch (e: Exception) {
                            PeerProbeResult(uri, host, dnsOk = true, tcpTested = true, tcpOk = false, latencyMs = -1, detail = "TCP 不可达 (${addr.hostAddress}:$port · ${e.message ?: "超时"})")
                        }
                    } else {
                        val ms = System.currentTimeMillis() - startMs
                        PeerProbeResult(uri, host, dnsOk = true, tcpTested = false, tcpOk = true, latencyMs = ms, detail = "DNS 已解析 (${addr.hostAddress})")
                    }
                } catch (_: UnknownHostException) {
                    PeerProbeResult(uri, host, dnsOk = false, tcpTested = false, tcpOk = false, latencyMs = -1, detail = "DNS 无法解析 (NXDOMAIN)")
                } catch (e: Exception) {
                    PeerProbeResult(uri, host, dnsOk = false, tcpTested = false, tcpOk = false, latencyMs = -1, detail = "探测异常: ${e.message ?: e.javaClass.simpleName}")
                }
            }
        }.awaitAll()
    }

    private suspend fun pollLoop(instanceName: String) {
        val startMs = System.currentTimeMillis()
        var loggedFirstInfo = false
        var lastSnapshot: EasyTierRuntimeSnapshot? = null
        val seenEvents = LinkedHashSet<String>()

        while (scope.isActive && !stopping) {
            try {
                val rawJson = EasyTierJNI.collectNetworkInfos(16)
                val snapshot = NetworkInfoParser.parse(rawJson, instanceName)

                if (snapshot != null) {
                    lastSnapshot = snapshot
                    if (!loggedFirstInfo) {
                        loggedFirstInfo = true
                        VpnStateStore.appendLog(
                            "收到核心状态: running=${snapshot.running}, ip=${snapshot.virtualIpv4Cidr ?: "分配中"}, 中继=${snapshot.publicServerCount}, 连接=${snapshot.activeConnectionCount}, 对端=${snapshot.peers.size}"
                        )
                    }

                    // Stream new EasyTier native events into log viewer (deduplicated).
                    for (ev in snapshot.events) {
                        if (seenEvents.add(ev)) {
                            if (seenEvents.size > 200) {
                                val it = seenEvents.iterator()
                                if (it.hasNext()) {
                                    it.next()
                                    it.remove()
                                }
                            }
                            VpnStateStore.appendLog("核心事件: ${NetworkInfoParser.formatCoreEvent(ev)}")
                        }
                    }

                    if (!snapshot.running && !snapshot.errorMsg.isNullOrBlank()) {
                        failAndStop("EasyTier 实例异常: ${snapshot.errorMsg}")
                        return
                    }

                    val localIp = snapshot.localIpv4
                    if (localIp != null) {
                        val routes = snapshot.routes.ifEmpty {
                            val net = NetworkInfoParser.computeSubnetNetwork(localIp, snapshot.prefixLength) ?: localIp
                            listOf(net to snapshot.prefixLength)
                        }
                        val sig = "$localIp/${snapshot.prefixLength}|${routes.joinToString(",") { "${it.first}/${it.second}" }}"

                        if (sig != appliedSignature || vpnInterface == null) {
                            establishAndAttachTun(instanceName, localIp, snapshot.prefixLength, routes, sig)
                        }

                        val peerDesc = when {
                            snapshot.peers.isNotEmpty() ->
                                "已连接 ${snapshot.peers.size} 台设备（本机 ${snapshot.virtualIpv4Cidr}）"
                            snapshot.publicServerCount > 0 || snapshot.activeConnectionCount > 0 ->
                                "组网已就绪（本机 ${snapshot.virtualIpv4Cidr}，等待电脑加入同一网络）"
                            else ->
                                "组网已就绪（本机 ${snapshot.virtualIpv4Cidr}）"
                        }

                        VpnStateStore.update {
                            it.copy(
                                phase = VpnPhase.CONNECTED,
                                statusMessage = peerDesc,
                                virtualIpv4 = snapshot.virtualIpv4Cidr,
                                peers = snapshot.peers,
                                errorMessage = null,
                                tunAttached = true,
                            )
                        }
                        updateNotification("已组网 · ${snapshot.virtualIpv4Cidr} · 对端 ${snapshot.peers.size}")
                    } else {
                        val elapsed = (System.currentTimeMillis() - startMs) / 1000L
                        val waitingText = if (snapshot.hasRelayOrPeerConnection) {
                            "已连通公共节点，正在等待分配虚拟 IP… (${elapsed}s)"
                        } else {
                            "正在连接公共节点… (${elapsed}s)"
                        }
                        VpnStateStore.update {
                            it.copy(
                                phase = VpnPhase.WAITING_VIRTUAL_IP,
                                statusMessage = waitingText,
                                peers = snapshot.peers,
                            )
                        }
                        if (elapsed >= DHCP_TIMEOUT_SECONDS) {
                            val diag = buildTimeoutDiagnostics(lastSnapshot)
                            VpnStateStore.appendLog("超时诊断: $diag")
                            val hint = if (snapshot.hasRelayOrPeerConnection) {
                                "已连上公共节点但未获得虚拟 IP（${DHCP_TIMEOUT_SECONDS}s），请确认电脑端 EasyTier 已启动且网络名/密钥一致"
                            } else {
                                "无法连接到公共节点（${DHCP_TIMEOUT_SECONDS}s，连接数=0），请点击「切换可用公共节点」更换节点后重试"
                            }
                            failAndStop(hint)
                            return
                        }
                    }
                } else {
                    val elapsed = (System.currentTimeMillis() - startMs) / 1000L
                    if (elapsed >= DHCP_TIMEOUT_SECONDS) {
                        val err = runCatching { EasyTierJNI.getLastError() }.getOrNull()
                        failAndStop("未能获取 EasyTier 运行状态（${elapsed}s）${if (!err.isNullOrBlank()) ": $err" else ""}")
                        return
                    }
                }
            } catch (ce: CancellationException) {
                throw ce
            } catch (t: Throwable) {
                Log.e(TAG, "Error in EasyTier poll loop", t)
                failAndStop("组网轮询失败: ${t.message ?: t.javaClass.simpleName}")
                return
            }

            val interval = if (VpnStateStore.status.value.tunAttached) POLL_CONNECTED_MS else POLL_CONNECTING_MS
            delay(interval)
        }
    }

    private fun buildTimeoutDiagnostics(snap: EasyTierRuntimeSnapshot?): String {
        if (snap == null) return "snapshot=null"
        val tailEvents = snap.events.takeLast(3).joinToString(" | ") { NetworkInfoParser.formatCoreEvent(it) }
        return "running=${snap.running}, err=${snap.errorMsg ?: "none"}, relay=${snap.publicServerCount}, conns=${snap.activeConnectionCount}, peers=${snap.peers.size}, events=${snap.events.size}" +
            if (tailEvents.isNotEmpty()) ", last=[$tailEvents]" else ""
    }

    private fun establishAndAttachTun(
        instanceName: String,
        localIp: String,
        prefixLength: Int,
        routes: List<Pair<String, Int>>,
        signature: String,
    ) {
        val builder = Builder()
            .setSession("远程互联 EasyTier")
            .setBlocking(false)
            .setMtu(DEFAULT_MTU)
            .addAddress(localIp, prefixLength)

        runCatching { builder.addAddress("fd00::1", 128) }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            builder.setMetered(false)
        }

        // Route ONLY virtual mesh subnets & safe peer routes (never 0.0.0.0/0),
        // and intentionally DO NOT disallow this app package so our built-in WebView + WebRTC
        // can reach the PC's virtual IP through this TUN while EasyTier's own TCP/UDP/STUN
        // packets go directly over physical Wi-Fi / cellular.
        for ((routeIp, routePrefix) in routes) {
            runCatching { builder.addRoute(routeIp, routePrefix) }
                .onFailure { Log.w(TAG, "Skipped invalid route $routeIp/$routePrefix", it) }
        }

        val newTun = builder.establish()
            ?: throw IllegalStateException("系统未能创建 VPN TUN 接口（可能未授权或被其他 VPN 占用）")

        val rc = try {
            EasyTierJNI.setTunFd(instanceName, newTun.fd)
        } catch (t: Throwable) {
            runCatching { newTun.close() }
            throw t
        }

        if (rc != 0) {
            val err = runCatching { EasyTierJNI.getLastError() }.getOrNull() ?: "rc=$rc"
            runCatching { newTun.close() }
            throw IllegalStateException("EasyTierJNI.setTunFd 失败: $err")
        }

        val oldTun = synchronized(fdLock) {
            if (stopping) {
                runCatching { newTun.close() }
                null
            } else {
                val prev = vpnInterface
                vpnInterface = newTun
                appliedSignature = signature
                prev
            }
        }
        runCatching { oldTun?.close() }

        val routeSummary = routes.joinToString(", ") { "${it.first}/${it.second}" }
        VpnStateStore.appendLog("TUN 建立并挂载成功: ip=$localIp/$prefixLength, fd=${newTun.fd}, routes=[$routeSummary]")
    }

    private fun pickAvailablePort(preferred: Int): Int {
        if (isPortFree(preferred)) return preferred
        return try {
            ServerSocket(0).use { it.localPort }
        } catch (_: Exception) {
            preferred
        }
    }

    private fun isPortFree(port: Int): Boolean {
        try {
            ServerSocket().use { s ->
                s.reuseAddress = true
                s.bind(InetSocketAddress("0.0.0.0", port))
            }
            DatagramSocket(null).use { d ->
                d.reuseAddress = true
                d.bind(InetSocketAddress("0.0.0.0", port))
            }
            return true
        } catch (_: Exception) {
            return false
        }
    }

    private fun closeTunOnly() {
        val old = synchronized(fdLock) {
            appliedSignature = null
            vpnInterface.also { vpnInterface = null }
        }
        runCatching { old?.close() }
    }

    private fun failAndStop(reason: String) {
        Log.e(TAG, reason)
        VpnStateStore.appendLog("错误: $reason")
        stopping = true
        runnerJob?.cancel()
        closeTunOnly()
        runCatching { EasyTierJNI.stopAllInstances() }
        VpnStateStore.update {
            it.copy(
                phase = VpnPhase.ERROR,
                statusMessage = "组网失败",
                errorMessage = reason,
                tunAttached = false,
            )
        }
        stopForegroundCompat()
        stopSelf()
    }

    private fun stopMeshAndSelf(reason: String) {
        stopping = true
        runnerJob?.cancel()
        runnerJob = null
        closeTunOnly()
        runCatching { EasyTierJNI.stopAllInstances() }
        activeInstanceName = null
        VpnStateStore.appendLog(reason)
        VpnStateStore.set(
            VpnStatus(
                phase = VpnPhase.DISCONNECTED,
                statusMessage = reason,
                tunAttached = false,
            )
        )
        stopForegroundCompat()
        stopSelf()
    }

    override fun onRevoke() {
        super.onRevoke()
        stopMeshAndSelf("系统 VPN 权限已收回或被其他 VPN 接管")
    }

    override fun onDestroy() {
        stopping = true
        runnerJob?.cancel()
        scope.cancel()
        closeTunOnly()
        runCatching { EasyTierJNI.stopAllInstances() }
        if (VpnStateStore.status.value.phase != VpnPhase.ERROR) {
            VpnStateStore.set(
                VpnStatus(
                    phase = VpnPhase.DISCONNECTED,
                    statusMessage = "已断开组网",
                    tunAttached = false,
                )
            )
        }
        stopForegroundCompat()
        super.onDestroy()
    }

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(
                CHANNEL_ID,
                getString(R.string.vpn_channel_name),
                NotificationManager.IMPORTANCE_LOW,
            ).apply {
                description = getString(R.string.vpn_channel_desc)
                setShowBadge(false)
            }
            getSystemService(NotificationManager::class.java)?.createNotificationChannel(channel)
        }
    }

    private fun buildNotification(text: String): Notification {
        val openAppIntent = PendingIntent.getActivity(
            this,
            0,
            Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val stopIntent = PendingIntent.getService(
            this,
            1,
            Intent(this, EasyTierVpnService::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_vpn_notification)
            .setContentTitle(getString(R.string.app_name))
            .setContentText(text)
            .setContentIntent(openAppIntent)
            .addAction(0, getString(R.string.vpn_action_stop), stopIntent)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .build()
    }

    private fun safeStartForeground(notification: Notification) {
        runCatching {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                startForeground(
                    NOTIFICATION_ID,
                    notification,
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE,
                )
            } else {
                startForeground(NOTIFICATION_ID, notification)
            }
        }.onFailure { err ->
            Log.w(TAG, "startForeground fallback to notify: ${err.message}")
            runCatching {
                getSystemService(NotificationManager::class.java)?.notify(NOTIFICATION_ID, notification)
            }
        }
    }

    private fun updateNotification(text: String) {
        runCatching {
            getSystemService(NotificationManager::class.java)?.notify(NOTIFICATION_ID, buildNotification(text))
        }
    }

    private fun stopForegroundCompat() {
        runCatching {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
                stopForeground(STOP_FOREGROUND_REMOVE)
            } else {
                @Suppress("DEPRECATION")
                stopForeground(true)
            }
        }
    }

    companion object {
        private const val TAG = "EasyTierVpnService"
        private const val CHANNEL_ID = "remote_input_easytier_vpn"
        private const val NOTIFICATION_ID = 1001
        private const val DEFAULT_MTU = 1380
        private const val DEFAULT_LISTEN_PORT = 11010
        private const val PEER_PROBE_TIMEOUT_MS = 2500
        private const val POLL_CONNECTING_MS = 400L
        private const val POLL_CONNECTED_MS = 2000L
        private const val DHCP_TIMEOUT_SECONDS = 30L

        const val ACTION_START = "com.remoteinput.android.vpn.ACTION_START"
        const val ACTION_STOP = "com.remoteinput.android.vpn.ACTION_STOP"
        const val EXTRA_NETWORK_NAME = "network_name"
        const val EXTRA_NETWORK_SECRET = "network_secret"
        const val EXTRA_PEER = "peer"
        const val EXTRA_INSTANCE_ID = "instance_id"

        fun start(
            context: Context,
            networkName: String,
            networkSecret: String,
            peer: String,
            instanceId: String,
        ) {
            val intent = Intent(context, EasyTierVpnService::class.java).apply {
                action = ACTION_START
                putExtra(EXTRA_NETWORK_NAME, networkName)
                putExtra(EXTRA_NETWORK_SECRET, networkSecret)
                putExtra(EXTRA_PEER, peer)
                putExtra(EXTRA_INSTANCE_ID, instanceId)
            }
            ContextCompat.startForegroundService(context, intent)
        }

        fun stop(context: Context) {
            val intent = Intent(context, EasyTierVpnService::class.java).apply {
                action = ACTION_STOP
            }
            runCatching { context.startService(intent) }
        }
    }
}
