package com.remoteinput.android

import android.content.Context
import android.net.Uri
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import android.webkit.WebResourceResponse
import java.io.ByteArrayInputStream
import java.net.Proxy
import java.net.URI
import java.net.URL
import java.security.KeyStore
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.ExecutorCompletionService
import java.util.concurrent.Executors
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import javax.net.ssl.HttpsURLConnection
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager
import org.json.JSONObject

private const val FLAGS = Base64.URL_SAFE or Base64.NO_WRAP or Base64.NO_PADDING
private fun encode(bytes: ByteArray) = Base64.encodeToString(bytes, FLAGS)

// The Android Keystore key never leaves the phone. Bind each saved bearer
// credential to the public key scanned on the PC.
internal class DeviceStore(context: Context) {
    private val prefs = context.getSharedPreferences("linked_hosts", Context.MODE_PRIVATE)
    private fun key(): SecretKey {
        val alias = "remote-input-devices-v1"
        val keys = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (keys.getKey(alias, null) as? SecretKey)?.let { return it }
        val gen = KeyGenerator.getInstance("AES", "AndroidKeyStore")
        gen.init(KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes("GCM").setEncryptionPaddings("NoPadding").build())
        return gen.generateKey()
    }

    fun remember(host: String, pin: String, lan: String, invite: String) {
        prefs.edit().putString("host", host).putString("pin", pin).putString("lan", lan)
            .putString("invite", invite).apply()
    }
    fun forget() { prefs.edit().clear().apply() }
    fun matches(host: String) = host.isNotEmpty() && prefs.getString("host", "") == host
    val pin get() = prefs.getString("pin", "").orEmpty()
    val lan get() = prefs.getString("lan", "").orEmpty()
    fun invitation(id: String) = if (id == pin) prefs.getString("invite", "").orEmpty() else ""
    fun save(id: String, secret: String) {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, key())
        cipher.updateAAD(id.toByteArray())
        val blob = encode(cipher.iv + cipher.doFinal(secret.toByteArray()))
        check(id == pin && prefs.edit().putString("device-$id", blob).remove("invite").commit())
    }
    fun load(id: String): String? {
        val blob = Base64.decode(prefs.getString("device-$id", null) ?: return null, FLAGS)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, blob, 0, 12))
        cipher.updateAAD(id.toByteArray())
        return String(cipher.doFinal(blob, 12, blob.size - 12))
    }
}

internal class MobileLink(private val context: Context, host: String) {
    private val store = DeviceStore(context)
    private val pin = store.pin
    private val routes = buildList {
        val uri = URI(host)
        require(uri.port in 1..65534 && uri.host != null)
        if (store.lan.isNotEmpty()) add("https://${store.lan}:${uri.port + 1}")
        add("https://${uri.host}:${uri.port + 1}")
    }.distinct()
    private val workers = Executors.newFixedThreadPool(2)
    private val trust = object : X509TrustManager {
        override fun getAcceptedIssuers() = emptyArray<X509Certificate>()
        override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = throw CertificateException()
        override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
            val leaf = chain.firstOrNull() ?: throw CertificateException()
            leaf.checkValidity()
            val digest = MessageDigest.getInstance("SHA-256").digest(leaf.publicKey.encoded)
            if (encode(digest) != pin) throw CertificateException("Wrong computer")
        }
    }
    private val factory = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }.socketFactory
    @Volatile private var lastRoute: String? = null
    fun verifiedLoginAddress(): String? {
        val mesh = routes.last()
        if (URI(mesh).host != "10.126.126.1") return null
        val vpn = com.remoteinput.android.vpn.VpnStateStore.status.value
        if (!vpn.tunAttached || vpn.virtualIpv4?.startsWith("10.126.126.") != true) return null
        val token = store.load(pin) ?: return null
        val status = request(mesh, "/api/windows-login", token, "")
        return if (status.code == 204) "10.126.126.1" else null
    }
    private data class Result(val code: Int, val body: String)

    private fun request(route: String, path: String, token: String = "", body: String? = null, next: String = ""): Result {
        val connection = URL(route + path).openConnection(Proxy.NO_PROXY) as HttpsURLConnection
        return try {
            connection.sslSocketFactory = factory
            // The QR authenticates the public key, independent of either changing IP.
            connection.setHostnameVerifier { _, session ->
                val key = session.peerCertificates.first().publicKey.encoded
                encode(MessageDigest.getInstance("SHA-256").digest(key)) == pin
            }
            connection.instanceFollowRedirects = false
            connection.useCaches = false
            connection.connectTimeout = 1800
            connection.readTimeout = if (body == null) 2400 else 12500
            if (token.isNotEmpty()) connection.setRequestProperty("Authorization", "Bearer $token")
            if (next.isNotEmpty()) connection.setRequestProperty("X-Device-Key", next)
            if (body != null) {
                connection.requestMethod = "POST"
                connection.doOutput = true
                connection.setRequestProperty("Content-Type", "application/json")
                connection.outputStream.use { it.write(body.toByteArray()) }
            }
            val code = connection.responseCode
            Result(code, if (code == 200) connection.inputStream.bufferedReader().use { it.readText() } else "{}")
        } finally { connection.disconnect() }
    }

    @Synchronized private fun info(retry: Boolean): Result {
        // Probe both pinned endpoints. If ICE or video failed, try the other
        // path first even if the previous HTTPS connection was faster.
        val queue = ExecutorCompletionService<Pair<String,Result>>(workers)
        // Never retry the one-time POST. Only retry read-only probes while the VPN settles.
        val previous = lastRoute
        val futures = routes.map { route ->
            queue.submit {
                fun probe(): Result = try {
                    request(route, "/api/info")
                } catch (_: javax.net.ssl.SSLException) {
                    Result(495, "{}")
                } catch (_: java.net.SocketTimeoutException) {
                    Result(504, "{}")
                } catch (_: java.net.ConnectException) {
                    Result(521, "{}")
                } catch (_: java.io.IOException) {
                    Result(502, "{}")
                }
                val first = probe()
                route to if (first.code in listOf(502, 504, 521)) {
                    Thread.sleep(700)
                    probe()
                } else first
            }
        }
        try {
            var fallback: Pair<String, Result>? = null
            val failures = mutableListOf<Int>()
            for (i in routes.indices) {
                val result = queue.take().get()
                if (result.second.code != 200) {
                    failures.add(result.second.code)
                    continue
                }
                fallback = result
                if (!retry || result.first != previous) break
            }
            val (route, probe) = fallback ?: return Result(
                listOf(403, 504, 521, 495).firstOrNull { it in failures } ?: 502, "{}"
            )
            lastRoute = route
            val invite = store.invitation(pin)
            if (invite.isNotEmpty()) {
                val next = encode(ByteArray(32).also { SecureRandom().nextBytes(it) })
                val pair = request(route, "/api/pair", invite, "", next)
                if (pair.code != 204) return pair
                try {
                    store.save(pin, next)
                } catch (_: Exception) {
                    return Result(507, "{}")
                }
            }
            val label = if (route == routes.first() && routes.size > 1) context.getString(R.string.host_lan) else if (routes.size > 1) "EasyTier" else context.getString(R.string.host_custom)
            return Result(200, JSONObject(probe.body).put("route", label).toString())
        } finally { futures.forEach { it.cancel(true) } }
    }

    @Synchronized private fun offer(sdp: String): Result {
        val route = lastRoute ?: return Result(502, "{}")
        val token = store.load(pin) ?: return Result(401, "{}")
        return request(route, "/api/offer", token, sdp)
    }

    // Only the packaged web UI is loaded. No native object is exposed to
    // network pages. The local URL contains SDP only, never a credential.
    fun intercept(uri: Uri): WebResourceResponse {
        val result = runCatching {
            require(uri.scheme == "https" && uri.authority == "controller.invalid")
            val path = uri.path.orEmpty()
            when (path) {
                "/api/info" -> info(uri.getQueryParameter("retry") == "1")
                "/api/local-offer" -> offer(requireNotNull(uri.getQueryParameter("sdp")))
                else -> {
                    return controllerAsset(context, uri)
                }
            }
        }.getOrElse { Result(502, "{}") }
        return WebResourceResponse("application/json", "utf-8", result.code, if (result.code == 200) "OK" else "Error",
            mapOf("Cache-Control" to "no-store"), ByteArrayInputStream(result.body.toByteArray()))
    }
    fun close() { workers.shutdownNow() }
}

internal fun controllerAsset(context: Context, uri: Uri): WebResourceResponse {
    if (uri.scheme != "https" || uri.authority != "controller.invalid") {
        return WebResourceResponse("text/plain", "utf-8", 403, "Forbidden", emptyMap(), null)
    }
    val path = uri.path.orEmpty()
    val name = if (path == "/") "index.html" else path.removePrefix("/")
    val mime = when (name) {
        "index.html" -> "text/html"
        "locale.js", "connection-check.js", "app-protocol.js", "app-session.js", "app-keyboard.js", "app-pointer.js",
        "gyro.js", "gamepad.js", "app.js", "controls.js", "layout.js", "video-offer.js", "input-guard.js" -> "application/javascript"
        "layout.css", "style.css" -> "text/css"
        else -> return WebResourceResponse("text/plain", "utf-8", 404, "Missing", emptyMap(), null)
    }
    return WebResourceResponse(mime, "utf-8", 200, "OK",
        mapOf(
            "Cache-Control" to "no-store",
            "Content-Security-Policy" to "default-src 'self'; media-src 'self' blob:; object-src 'none'; frame-src 'none'; base-uri 'none'; form-action 'none'"
        ),
        context.assets.open(name))
}
