package com.remoteinput.android

import com.remoteinput.android.model.AppConfig
import com.remoteinput.android.vpn.PeerNodeSummary
import com.remoteinput.android.vpn.VpnPhase
import com.remoteinput.android.vpn.VpnStatus
import org.junit.Assert.assertEquals
import org.junit.Test

class ConnectionGuideTest {
    private val lan = AppConfig(hostUrl = "http://192.168.1.40:18443", pairCode = "private")
    private val mesh = lan.copy(networkName = "private", networkSecret = "secret")
    private val active = VpnStatus(phase = VpnPhase.CONNECTED, networkName = mesh.networkName,
        networkSecretHash = mesh.networkSecret.hashCode(), peerRaw = mesh.peer, tunAttached = true,
        peers = listOf(PeerNodeSummary("private", "10.0.0.7", 1)))

    @Test fun temporaryAndPairedLanShareTheDirectPath() {
        assertEquals(true, ConnectionGuide.useDirect(lan))
        assertEquals(true, ConnectionGuide.useDirect(lan.copy(pairCode = "")))
        assertEquals(false, ConnectionGuide.useDirect(mesh))
        assertEquals(false, ConnectionGuide.useDirect(mesh.copy(networkName = "")))
        assertEquals(false, ConnectionGuide.useDirect(mesh.copy(networkSecret = "")))
    }

    @Test fun lanDoesNotRequireVpn() {
        assertEquals(ConnectionGuide.SETUP, ConnectionGuide.inspect(AppConfig(), active, false))
        assertEquals(ConnectionGuide.DIRECT, ConnectionGuide.inspect(lan, VpnStatus(phase = VpnPhase.ERROR), false))
        assertEquals(ConnectionGuide.INVITE, ConnectionGuide.inspect(lan, active, true))
        assertEquals(ConnectionGuide.ADDRESS, ConnectionGuide.inspect(lan.copy(hostUrl = "file:///test"), active, false))
    }

    @Test fun incompleteOrUnrelatedMeshNeverClaimsReadiness() {
        assertEquals(ConnectionGuide.MESH_CONFIG, ConnectionGuide.inspect(mesh.copy(networkSecret = ""), active, false))
        assertEquals(ConnectionGuide.PEER, ConnectionGuide.inspect(mesh.copy(peer = "bad"), active, false))
        assertEquals(ConnectionGuide.OTHER_MESH, ConnectionGuide.inspect(mesh.copy(networkName = "other"), active, false))
        assertEquals(ConnectionGuide.NO_PEERS, ConnectionGuide.inspect(mesh, active.copy(peers = emptyList()), false))
        assertEquals(ConnectionGuide.WAIT, ConnectionGuide.inspect(mesh, active.copy(tunAttached = false), false))
    }

    @Test fun meshStagesAndReportPrivacy() {
        assertEquals(ConnectionGuide.START, ConnectionGuide.inspect(mesh, VpnStatus(), false))
        assertEquals(ConnectionGuide.WAIT, ConnectionGuide.inspect(mesh, VpnStatus(phase = VpnPhase.WAITING_VIRTUAL_IP), false))
        assertEquals(ConnectionGuide.INVITE, ConnectionGuide.inspect(mesh, active, true))
        assertEquals("AstraFerry / Android / READY", ConnectionGuide.inspect(mesh, active, false).report())
        val failure = active.copy(phase = VpnPhase.ERROR, errorMessage = "secret 10.0.0.7")
        assertEquals("AstraFerry / Android / VPN_ERROR", ConnectionGuide.inspect(mesh, failure, false).report())
    }
}
