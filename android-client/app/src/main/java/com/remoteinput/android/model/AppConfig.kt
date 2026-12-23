package com.remoteinput.android.model

import android.content.Context
import java.util.UUID

data class PeerPreset(
    val label: String,
    val uri: String,
)

data class AppConfig(
    val networkName: String = "",
    val networkSecret: String = "",
    val peer: String = DEFAULT_PEER,
    val hostUrl: String = "",
    val pairCode: String = "",
    val instanceId: String = "",
) {
    companion object {
        // Verified live China mainland relay-capable EasyTier public nodes (100% uptime, <90ms)
        const val DEFAULT_PEER = "tcp://183.230.36.171:11010,tcp://easytier.weiai.org.cn:11010"
        const val DEFAULT_PORT = 18443

        val RETIRED_PUBLIC_HOSTS = setOf(
            "public.easytier.top",
            "public.easytier.cn",
            "public2.easytier.cn",
            "public2.easytier.top",
            "easytier.public.kkrainbow.top",
        )

        val PEER_PRESETS = listOf(
            PeerPreset(
                "推荐双节点（重庆移动 + 厦门电信 · 可中转）",
                DEFAULT_PEER,
            ),
            PeerPreset(
                "重庆移动跨网专线（可中转）",
                "tcp://183.230.36.171:11010",
            ),
            PeerPreset(
                "厦门电信节点（可中转）",
                "tcp://easytier.weiai.org.cn:11010",
            ),
            PeerPreset(
                "杭州阿里云节点（限速中转）",
                "tcp://et-cn-02.kivotos.online:11010",
            ),
            PeerPreset(
                "日本风起社节点（可中转）",
                "tcp://161.33.207.13:51010",
            ),
        )

        fun isRetiredDefaultPeerSpec(rawPeer: String): Boolean {
            val entries = rawPeer
                .split(',', ';', ' ', '\t', '\r', '\n')
                .map { it.trim() }
                .filter { it.isNotEmpty() }
            if (entries.isEmpty()) return true
            return entries.all { uri ->
                val host = extractPeerHost(uri)?.lowercase()
                host != null && host in RETIRED_PUBLIC_HOSTS
            }
        }

        fun extractPeerHost(uri: String): String? {
            val afterScheme = uri.substringAfter("://", "")
            if (afterScheme.isEmpty()) return null
            val authority = afterScheme.substringBefore('/').trim()
            if (authority.isEmpty()) return null
            return if (authority.startsWith("[")) {
                authority.substringAfter("[").substringBefore("]")
            } else {
                authority.substringBefore(':')
            }.takeIf { it.isNotBlank() }
        }
    }
}

class ConfigRepository(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)

    fun load(): AppConfig {
        var instanceId = prefs.getString(KEY_INSTANCE_ID, null).orEmpty().trim()
        if (instanceId.isEmpty()) {
            instanceId = UUID.randomUUID().toString()
            prefs.edit().putString(KEY_INSTANCE_ID, instanceId).apply()
        }
        val rawPeer = prefs.getString(KEY_PEER, AppConfig.DEFAULT_PEER).orEmpty().trim()
        val effectivePeer = if (AppConfig.isRetiredDefaultPeerSpec(rawPeer)) {
            prefs.edit().putString(KEY_PEER, AppConfig.DEFAULT_PEER).apply()
            AppConfig.DEFAULT_PEER
        } else {
            rawPeer
        }
        return AppConfig(
            networkName = prefs.getString(KEY_NETWORK_NAME, "").orEmpty(),
            networkSecret = prefs.getString(KEY_NETWORK_SECRET, "").orEmpty(),
            peer = effectivePeer,
            hostUrl = prefs.getString(KEY_HOST_URL, "").orEmpty(),
            pairCode = prefs.getString(KEY_PAIR_CODE, "").orEmpty(),
            instanceId = instanceId,
        )
    }

    fun save(config: AppConfig) {
        val id = config.instanceId.ifBlank {
            prefs.getString(KEY_INSTANCE_ID, null).orEmpty().ifBlank { UUID.randomUUID().toString() }
        }
        prefs.edit()
            .putString(KEY_NETWORK_NAME, config.networkName.trim())
            .putString(KEY_NETWORK_SECRET, config.networkSecret.trim())
            .putString(KEY_PEER, config.peer.trim().ifBlank { AppConfig.DEFAULT_PEER })
            .putString(KEY_HOST_URL, config.hostUrl.trim())
            .putString(KEY_PAIR_CODE, config.pairCode.trim())
            .putString(KEY_INSTANCE_ID, id)
            .apply()
    }

    companion object {
        private const val PREFS_NAME = "remote_input_android_prefs"
        private const val KEY_NETWORK_NAME = "network_name"
        private const val KEY_NETWORK_SECRET = "network_secret"
        private const val KEY_PEER = "peer"
        private const val KEY_HOST_URL = "host_url"
        private const val KEY_PAIR_CODE = "pair_code"
        private const val KEY_INSTANCE_ID = "instance_id"
    }
}
