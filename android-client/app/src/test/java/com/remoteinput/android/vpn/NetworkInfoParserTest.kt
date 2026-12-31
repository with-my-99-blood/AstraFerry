package com.remoteinput.android.vpn

import com.remoteinput.android.model.AppConfig
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class NetworkInfoParserTest {

    @Test
    fun parsesRealEasyTier264ProtobufJsonWithPublicServerAndEvents() {
        // 10.126.126.2 = (10<<24)|(126<<16)|(126<<8)|2 = 176061954
        // 10.126.126.1 = 176061953
        val sampleJson = """
            {
              "map": {
                "ri-demo": {
                  "dev_name": "tun0",
                  "running": true,
                  "error_msg": "",
                  "my_node_info": {
                    "hostname": "OnePlus-Ace6",
                    "virtual_ipv4": {
                      "address": { "addr": 176061954 },
                      "network_length": 24
                    }
                  },
                  "events": [
                    "{\"time\":\"2026-12-23T02:20:00Z\",\"event\":{\"Connecting\":\"tcp://183.230.36.171:11010\"}}",
                    "{\"time\":\"2026-12-23T02:20:01Z\",\"event\":{\"DhcpIpv4Changed\":[null,\"10.126.126.2/24\"]}}"
                  ],
                  "routes": [
                    {
                      "peer_id": 1001,
                      "hostname": "public-relay-cq",
                      "cost": 1,
                      "feature_flag": { "is_public_server": true }
                    },
                    {
                      "peer_id": 1002,
                      "hostname": "DESKTOP-PC",
                      "cost": 1,
                      "ipv4_addr": {
                        "address": { "addr": 176061953 },
                        "network_length": 24
                      },
                      "proxy_cidrs": ["0.0.0.0/0", "127.0.0.0/8", "172.20.0.0/24"]
                    }
                  ],
                  "peers": [
                    {
                      "peer_id": 1001,
                      "conns": [
                        { "conn_id": "c1", "is_closed": false }
                      ]
                    }
                  ]
                }
              }
            }
        """.trimIndent()

        val snap = NetworkInfoParser.parse(sampleJson, "ri-demo")
        assertNotNull(snap)
        assertTrue(snap!!.running)
        assertNull(snap.errorMsg)
        assertEquals("tun0", snap.devName)
        assertEquals("10.126.126.2", snap.localIpv4)
        assertEquals("10.126.126.2/24", snap.virtualIpv4Cidr)
        assertEquals(1, snap.publicServerCount)
        assertEquals(1, snap.activeConnectionCount)
        assertTrue(snap.hasRelayOrPeerConnection)
        assertEquals(2, snap.events.size)
        assertTrue(NetworkInfoParser.formatCoreEvent(snap.events[0]).contains("正在连接节点"))
        assertTrue(NetworkInfoParser.formatCoreEvent(snap.events[1]).contains("DHCP 分配虚拟 IP"))

        // Public server must be separated from clickable PC mesh peers.
        assertEquals(1, snap.peers.size)
        assertEquals("DESKTOP-PC", snap.peers[0].hostname)
        assertEquals("10.126.126.1", snap.peers[0].ipv4)

        // Default route 0.0.0.0/0 and loopback 127.0.0.0/8 must be rejected; mesh subnet + valid proxy CIDR kept.
        assertTrue(snap.routes.contains("10.126.126.0" to 24))
        assertTrue(snap.routes.contains("172.20.0.0" to 24))
        assertTrue(snap.routes.none { it.second < 8 || it.first.startsWith("127.") })
    }

    @Test
    fun parsesCamelCaseAndStringEncodedUint32Ipv4() {
        val camelJson = """
            {
              "map": {
                "net1": {
                  "running": true,
                  "myNodeInfo": {
                    "virtualIpv4": {
                      "address": { "addr": "176061954" },
                      "networkLength": 24
                    }
                  },
                  "peerRoutePairs": [
                    {
                      "route": {
                        "hostname": "WIN-HOST",
                        "cost": 1,
                        "ipv4Addr": {
                          "address": { "addr": "176061953" },
                          "networkLength": 24
                        }
                      }
                    }
                  ]
                }
              }
            }
        """.trimIndent()

        val snap = NetworkInfoParser.parse(camelJson, "net1")
        assertNotNull(snap)
        assertEquals("10.126.126.2/24", snap!!.virtualIpv4Cidr)
        assertEquals(1, snap.peers.size)
        assertEquals("10.126.126.1", snap.peers[0].ipv4)
    }

    @Test
    fun detectsRetiredEasyTierPublicDomains() {
        assertTrue(AppConfig.isRetiredDefaultPeerSpec("tcp://public.easytier.top:11010"))
        assertTrue(AppConfig.isRetiredDefaultPeerSpec("tcp://public.easytier.cn:11010"))
        assertFalse(AppConfig.isRetiredDefaultPeerSpec("tcp://183.230.36.171:11010"))
        assertFalse(AppConfig.isRetiredDefaultPeerSpec(AppConfig.DEFAULT_PEER))
    }

    @Test
    fun peerRouteCostDistinguishesDirectP2pFromRelay() {
        assertTrue(PeerNodeSummary("DESKTOP-PC", "10.126.126.1", 1).isDirectP2p)
        assertFalse(PeerNodeSummary("DESKTOP-PC", "10.126.126.1", 2).isDirectP2p)
        assertFalse(PeerNodeSummary("DESKTOP-PC", "10.126.126.1", 0).isDirectP2p)
    }
}
