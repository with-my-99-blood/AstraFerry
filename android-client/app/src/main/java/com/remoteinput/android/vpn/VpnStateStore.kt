package com.remoteinput.android.vpn

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

enum class VpnPhase {
    DISCONNECTED,
    STARTING_CORE,
    WAITING_VIRTUAL_IP,
    CONNECTED,
    ERROR,
}

data class VpnStatus(
    val phase: VpnPhase = VpnPhase.DISCONNECTED,
    val networkName: String = "",
    val networkSecretHash: Int = 0,
    val peerRaw: String = "",
    val statusMessage: String = "未连接",
    val virtualIpv4: String? = null,
    val peers: List<PeerNodeSummary> = emptyList(),
    val errorMessage: String? = null,
    val tunAttached: Boolean = false,
) {
    fun matchesConfig(networkName: String, networkSecret: String, peerRaw: String): Boolean {
        return this.networkName == networkName.trim() &&
            this.networkSecretHash == networkSecret.trim().hashCode() &&
            this.peerRaw == peerRaw.trim()
    }
}

object VpnStateStore {
    private const val MAX_LOG_LINES = 100
    private val logLock = Any()
    private val logLines = ArrayDeque<String>(MAX_LOG_LINES)

    private val _status = MutableStateFlow(VpnStatus())
    val status: StateFlow<VpnStatus> = _status.asStateFlow()

    private val _logs = MutableStateFlow<List<String>>(emptyList())
    val logs: StateFlow<List<String>> = _logs.asStateFlow()

    fun update(transform: (VpnStatus) -> VpnStatus) {
        _status.value = transform(_status.value)
    }

    fun set(newStatus: VpnStatus) {
        _status.value = newStatus
    }

    fun appendLog(message: String) {
        val ts = SimpleDateFormat("HH:mm:ss", Locale.US).format(Date())
        val line = "[$ts] $message"
        synchronized(logLock) {
            if (logLines.size >= MAX_LOG_LINES) {
                logLines.removeFirst()
            }
            logLines.addLast(line)
            _logs.value = logLines.toList()
        }
    }

    fun clearLogs() {
        synchronized(logLock) {
            logLines.clear()
            _logs.value = emptyList()
        }
    }
}
