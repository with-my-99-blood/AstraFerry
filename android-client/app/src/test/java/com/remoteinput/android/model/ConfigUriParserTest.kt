package com.remoteinput.android.model

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ConfigUriParserTest {
    @Test fun peerUsesLauncherDefaultAndPreservesCustomPorts() {
        assertEquals("http://192.168.1.2:8766", ConfigUriParser.peerUrl("192.168.1.2", ""))
        assertEquals("http://192.168.1.2:18443", ConfigUriParser.peerUrl("192.168.1.2", "http://10.0.0.1:18443"))
        assertEquals("http://192.168.1.2:8765", ConfigUriParser.peerUrl("192.168.1.2", "10.0.0.1:8765"))
    }

    @Test fun transportPolicy() {
        for (host in listOf("10.0.0.1", "172.16.0.1", "172.31.255.1", "192.168.1.2", "100.64.0.1", "100.127.255.1")) {
            assertEquals("http://$host", ConfigUriParser.normalizeHostUrl(host))
            assertEquals("https://$host", ConfigUriParser.normalizeHostUrl("https://$host"))
        }
        for (host in listOf("example.org", "203.0.113.1", "100.128.0.1", "172.32.0.1", "010.0.0.1", "192.168.0.1.example.org", "name@10.0.0.1")) {
            assertNull(ConfigUriParser.normalizeHostUrl("http://$host"))
        }
        assertEquals("https://example.org:443", ConfigUriParser.normalizeHostUrl("example.org:443"))
        assertNull(ConfigUriParser.parse("remoteinput://mesh?host=http%3A%2F%2Fexample.org&net=demo"))
    }

    @Test
    fun readsDualRouteInviteWithoutMakingItALegacyCode() {
        val pin = "a".repeat(43)
        val invite = "b".repeat(43)
        val cfg = ConfigUriParser.parse("remoteinput://mesh?host=http%3A%2F%2F10.126.126.1%3A8766&pin=$pin&invite=$invite&lan=192.168.2.3")!!
        assertEquals("http://10.126.126.1:8766", cfg.hostUrl)
        assertEquals("192.168.2.3", cfg.lan)
        assertEquals(pin, cfg.pin)
        assertEquals(invite, cfg.invite)
        assertNull(cfg.pairCode)
    }


    @Test
    fun parsesFullLauncherMeshUri() {
        val uri =
            "remoteinput://mesh?host=http%3A%2F%2F10.126.126.1%3A18443&net=ri-abc123&sec=s3cr%2Bt99&peer=tcp%3A%2F%2Fpublic.easytier.top%3A11010&code=A1B2C3D4E5F6"
        val parsed = ConfigUriParser.parse(uri)
        assertNotNull(parsed)
        assertTrue(parsed!!.isMeshUri)
        assertEquals("http://10.126.126.1:18443", parsed.hostUrl)
        assertEquals("ri-abc123", parsed.networkName)
        assertEquals("s3cr+t99", parsed.networkSecret)
        assertEquals("tcp://public.easytier.top:11010", parsed.peer)
        assertEquals("A1B2C3D4E5F6", parsed.pairCode)
    }

    @Test
    fun parsesMeshUriEmbeddedInSharedMessage() {
        val msg = "电脑端一键配置：\nremoteinput://mesh?host=http%3A%2F%2F10.126.126.1%3A18443&net=demo&sec=pass123\n复制到手机端粘贴即可"
        val parsed = ConfigUriParser.parse(msg)
        assertNotNull(parsed)
        assertTrue(parsed!!.isMeshUri)
        assertEquals("http://10.126.126.1:18443", parsed.hostUrl)
        assertEquals("demo", parsed.networkName)
        assertEquals("pass123", parsed.networkSecret)
        assertNull(parsed.pairCode)
    }

    @Test
    fun parsesPlainHttpUrlWithOptionalCode() {
        val parsed = ConfigUriParser.parse("http://192.168.1.50:18443/?code=1234567890AB")
        assertNotNull(parsed)
        assertFalse(parsed!!.isMeshUri)
        assertEquals("http://192.168.1.50:18443", parsed.hostUrl)
        assertEquals("1234567890AB", parsed.pairCode)
    }

    @Test
    fun normalizesBareHostPort() {
        val parsed = ConfigUriParser.parse("10.126.126.1:18443")
        assertNotNull(parsed)
        assertEquals("http://10.126.126.1:18443", parsed!!.hostUrl)
    }

    @Test
    fun rejectsUnrelatedText() {
        assertNull(ConfigUriParser.parse("hello world"))
        assertNull(ConfigUriParser.parse(""))
    }
}
