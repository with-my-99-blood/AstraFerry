package com.remoteinput.android.vpn

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class EasyTierTomlBuilderTest {

    @Test
    fun buildsValidEasyTier264Toml() {
        val toml = EasyTierTomlBuilder.build(
            networkName = "ri-demo01",
            networkSecret = "secret_99",
            peers = listOf("tcp://public.easytier.top:11010", "udp://peer2.example.com:11010"),
            instanceId = "11111111-2222-3333-4444-555555555555",
            hostname = "OnePlus Ace 6",
            listenPort = 11010,
        )

        assertTrue(toml.contains("""instance_name = "ri-demo01""""))
        assertTrue(toml.contains("""instance_id = "11111111-2222-3333-4444-555555555555""""))
        assertTrue(toml.contains("""hostname = "OnePlus-Ace-6""""))
        assertTrue(toml.contains("dhcp = true"))
        assertTrue(toml.contains("[network_identity]"))
        assertTrue(toml.contains("""network_name = "ri-demo01""""))
        assertTrue(toml.contains("""network_secret = "secret_99""""))
        assertTrue(toml.contains("[[peer]]\nuri = \"tcp://public.easytier.top:11010\"") ||
            toml.contains("[[peer]]\r\nuri = \"tcp://public.easytier.top:11010\""))
        assertTrue(toml.contains("uri = \"udp://peer2.example.com:11010\""))
        assertTrue(toml.contains("[flags]"))
        assertTrue(toml.contains("disable_upnp = true"))
    }

    @Test
    fun parsesAndValidatesPeers() {
        val peers = EasyTierTomlBuilder.parsePeers("tcp://public.easytier.top:11010, udp://1.2.3.4:11010")
        assertEquals(2, peers.size)
        assertNull(EasyTierTomlBuilder.validatePeers(peers))
        assertNotNull(EasyTierTomlBuilder.validatePeers(listOf("not-a-uri")))
    }
}
