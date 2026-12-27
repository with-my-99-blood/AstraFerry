package com.remoteinput.android

import com.remoteinput.android.model.AppConfig
import com.remoteinput.android.model.ConfigUriParser
import com.remoteinput.android.vpn.EasyTierTomlBuilder
import com.remoteinput.android.vpn.VpnPhase
import com.remoteinput.android.vpn.VpnStatus

// Only constant labels and state codes are shareable. Never stringify configuration or VPN logs.
internal enum class ConnectionGuide(val hint: Int) {
    SETUP(R.string.pair_help),
    ADDRESS(R.string.valid_url),
    DIRECT(R.string.check_direct),
    INVITE(R.string.check_invite),
    MESH_CONFIG(R.string.need_mesh),
    PEER(R.string.check_peer),
    START(R.string.check_start),
    WAIT(R.string.check_wait),
    VPN_ERROR(R.string.check_vpn_error),
    OTHER_MESH(R.string.check_other_mesh),
    NO_PEERS(R.string.check_no_peers),
    READY(R.string.check_ready);

    fun report() = "AstraFerry / Android / $name"

    companion object {
        fun useDirect(cfg: AppConfig) = cfg.networkName.isBlank() && cfg.networkSecret.isBlank()

        fun inspect(cfg: AppConfig, status: VpnStatus, pending: Boolean): ConnectionGuide {
            if (cfg.hostUrl.isNotBlank() && ConfigUriParser.normalizeHostUrl(cfg.hostUrl) == null) return ADDRESS
            if (useDirect(cfg)) {
                if (cfg.hostUrl.isBlank()) return SETUP
                return if (pending) INVITE else DIRECT
            }
            if (cfg.networkName.isBlank() || cfg.networkSecret.isBlank()) return MESH_CONFIG
            if (EasyTierTomlBuilder.validatePeers(EasyTierTomlBuilder.parsePeers(cfg.peer)) != null) return PEER
            return when (status.phase) {
                VpnPhase.DISCONNECTED -> START
                VpnPhase.STARTING_CORE, VpnPhase.WAITING_VIRTUAL_IP -> WAIT
                VpnPhase.ERROR -> VPN_ERROR
                VpnPhase.CONNECTED -> when {
                    !status.matchesConfig(cfg.networkName, cfg.networkSecret, cfg.peer) -> OTHER_MESH
                    !status.tunAttached -> WAIT
                    status.peers.isEmpty() -> NO_PEERS
                    cfg.hostUrl.isBlank() -> SETUP
                    pending -> INVITE
                    else -> READY
                }
            }
        }
    }
}
