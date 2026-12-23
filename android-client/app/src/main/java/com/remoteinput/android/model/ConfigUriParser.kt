package com.remoteinput.android.model

import java.net.URI
import java.net.URLDecoder
import java.nio.charset.StandardCharsets

/**
 * Result of parsing clipboard text, deep link URI, or scanned QR code.
 */
data class ParsedImportConfig(
    val hostUrl: String? = null,
    val networkName: String? = null,
    val networkSecret: String? = null,
    val peer: String? = null,
    val pairCode: String? = null,
    val isMeshUri: Boolean = false,
    val pin: String? = null,
    val invite: String? = null,
    val lan: String? = null,
) {
    fun hasAnyField(): Boolean =
        !hostUrl.isNullOrBlank() ||
            !networkName.isNullOrBlank() ||
            !networkSecret.isNullOrBlank() ||
            !peer.isNullOrBlank() ||
            !pairCode.isNullOrBlank()
}

object ConfigUriParser {
    private val MESH_URI_REGEX = Regex("""remoteinput://mesh\?[^\s]+""", RegexOption.IGNORE_CASE)
    private val HTTP_URL_REGEX = Regex("""https?://[^\s]+""", RegexOption.IGNORE_CASE)

    /**
     * Parses either:
     * 1) `remoteinput://mesh?host=...&net=...&sec=...&peer=...&code=...` (including text containing it)
     * 2) Plain `http://...` or `https://...` host URL (optionally extracting `code` query param)
     * 3) Bare `host:port` (e.g. `10.126.126.1:18443`)
     */
    fun parse(rawInput: String?): ParsedImportConfig? {
        val text = rawInput?.trim().orEmpty()
        if (text.isEmpty()) return null

        // 1. Prefer embedded or direct `remoteinput://mesh?...`
        val meshMatch = MESH_URI_REGEX.find(text)?.value
        if (meshMatch != null) {
            val parsed = parseMeshUri(meshMatch)
            if (parsed != null && parsed.hasAnyField()) return parsed
        }

        // 2. Plain HTTP(S) URL (possibly inside a copied multi-line snippet)
        val httpMatch = HTTP_URL_REGEX.find(text)?.value?.trimEnd(',', ';', '.', ')', ']', '"', '\'')
        if (httpMatch != null) {
            val normalized = normalizeHostUrl(httpMatch) ?: return null
            val queryParams = parseQueryString(extractRawQuery(httpMatch))
            val code = queryParams["code"]?.trim()?.takeIf { it.isNotEmpty() }
            val cleanHost = stripQueryAndFragment(normalized)
            return ParsedImportConfig(
                hostUrl = cleanHost,
                pairCode = code,
                isMeshUri = false,
            )
        }

        // 3. Bare IP:port or host:port
        if (!text.contains(' ') && !text.contains('\n') && text.contains(':')) {
            val normalized = normalizeHostUrl("http://$text")
            if (normalized != null) {
                return ParsedImportConfig(hostUrl = normalized, isMeshUri = false)
            }
        }

        return null
    }

    /**
     * Normalizes a user-typed host URL. Adds `http://` when scheme is omitted and validates host/scheme.
     */
    fun normalizeHostUrl(raw: String?): String? {
        val trimmed = raw?.trim().orEmpty()
        if (trimmed.isEmpty()) return null
        val withScheme = if (trimmed.startsWith("http://", ignoreCase = true) ||
            trimmed.startsWith("https://", ignoreCase = true)
        ) {
            trimmed
        } else if (!trimmed.contains("://")) {
            "http://$trimmed"
        } else {
            return null
        }

        return try {
            val uri = URI(withScheme)
            val scheme = uri.scheme?.lowercase() ?: return null
            if (scheme != "http" && scheme != "https") return null
            val host = uri.host ?: return null
            if (host.isBlank()) return null
            withScheme.trimEnd('/')
        } catch (_: Exception) {
            null
        }
    }

    fun extractHostIp(hostUrl: String?): String? {
        val normalized = normalizeHostUrl(hostUrl) ?: return null
        return try {
            URI(normalized).host?.trim('[', ']')?.takeIf { it.isNotBlank() }
        } catch (_: Exception) {
            null
        }
    }

    private fun parseMeshUri(rawUri: String): ParsedImportConfig? {
        val queryStart = rawUri.indexOf('?')
        if (queryStart < 0 || queryStart + 1 >= rawUri.length) return null
        val rawQuery = rawUri.substring(queryStart + 1).substringBefore('#')
        val params = parseQueryString(rawQuery)
        if (params.isEmpty()) return null

        val host = params["host"]?.trim()?.let { normalizeHostUrl(it) ?: it.ifBlank { null } }
        val net = params["net"]?.trim()?.takeIf { it.isNotEmpty() }
            ?: params["network"]?.trim()?.takeIf { it.isNotEmpty() }
        val sec = params["sec"]?.trim()?.takeIf { it.isNotEmpty() }
            ?: params["secret"]?.trim()?.takeIf { it.isNotEmpty() }
        val peer = params["peer"]?.trim()?.takeIf { it.isNotEmpty() }
            ?: params["peers"]?.trim()?.takeIf { it.isNotEmpty() }
        val code = params["code"]?.trim()?.takeIf { it.isNotEmpty() }

        return ParsedImportConfig(
            hostUrl = host,
            networkName = net,
            networkSecret = sec,
            peer = peer,
            pairCode = code,
            isMeshUri = true,
            pin = params["pin"],
            invite = params["invite"],
            lan = params["lan"],
        )
    }

    private fun extractRawQuery(url: String): String {
        val qIdx = url.indexOf('?')
        if (qIdx < 0 || qIdx + 1 >= url.length) return ""
        return url.substring(qIdx + 1).substringBefore('#')
    }

    private fun stripQueryAndFragment(url: String): String {
        return url.substringBefore('?').substringBefore('#').trimEnd('/')
    }

    internal fun parseQueryString(rawQuery: String): Map<String, String> {
        if (rawQuery.isBlank()) return emptyMap()
        val result = LinkedHashMap<String, String>()
        for (pair in rawQuery.split('&')) {
            if (pair.isEmpty()) continue
            val eqIdx = pair.indexOf('=')
            val rawKey = if (eqIdx >= 0) pair.substring(0, eqIdx) else pair
            val rawValue = if (eqIdx >= 0) pair.substring(eqIdx + 1) else ""
            val key = decodeComponent(rawKey).lowercase()
            if (key.isEmpty()) continue
            result[key] = decodeComponent(rawValue)
        }
        return result
    }

    private fun decodeComponent(raw: String): String {
        // Preserve literal '+' when percent-encoded by Uri.EscapeDataString (which uses %20 for space).
        val safe = raw.replace("+", "%2B")
        return try {
            URLDecoder.decode(safe, StandardCharsets.UTF_8.name())
        } catch (_: Exception) {
            raw
        }
    }
}
