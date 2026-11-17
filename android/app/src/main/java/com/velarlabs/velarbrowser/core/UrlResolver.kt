package com.velarlabs.velarbrowser.core

import java.net.URI
import java.net.URLEncoder

object UrlResolver {
    const val GOOGLE = "https://www.google.com/search?q={0}"
    const val DUCKDUCKGO = "https://duckduckgo.com/?q={0}"
    const val BING = "https://www.bing.com/search?q={0}"

    fun templateFor(engine: String?): String = when (engine?.lowercase()) {
        "duckduckgo" -> DUCKDUCKGO
        "bing" -> BING
        else -> GOOGLE
    }

    fun resolve(input: String, template: String = GOOGLE): String {
        val value = input.trim()
        if (value.isEmpty()) return "about:blank"
        if (value.startsWith("about:") || value.startsWith("file:")) return value
        if (value.startsWith("http://", true) || value.startsWith("https://", true)) {
            return ensureTrailingSlash(value)
        }
        if (isDomain(value)) return "https://$value/"
        val query = URLEncoder.encode(value, "UTF-8")
        return template.replace("{0}", query)
    }

    fun upgradeToHttps(url: String): String =
        if (url.startsWith("http://", true)) "https://" + url.substring(7) else url

    fun hostKey(url: String): String {
        return try {
            val uri = URI(url)
            val scheme = uri.scheme?.lowercase() ?: return ""
            if (scheme != "http" && scheme != "https") return ""
            uri.host?.lowercase()?.removePrefix("www.") ?: ""
        } catch (e: Exception) {
            ""
        }
    }

    fun isWebUrl(url: String?): Boolean {
        if (url == null) return false
        return url.startsWith("http://", true) || url.startsWith("https://", true)
    }

    private fun isDomain(value: String): Boolean {
        if (value.any { it.isWhitespace() }) return false
        val host = value.substringBefore('/').substringBefore('?').substringBefore('#').substringBefore(':')
        if (host.isEmpty() || host.startsWith('.') || host.endsWith('.')) return false
        val labels = host.split('.')
        return labels.size >= 2 && labels.all { it.isNotEmpty() }
    }

    private fun ensureTrailingSlash(url: String): String {
        return try {
            val uri = URI(url)
            val scheme = uri.scheme?.lowercase() ?: return url
            if ((scheme == "http" || scheme == "https") &&
                uri.path.isNullOrEmpty() && uri.query == null && uri.fragment == null &&
                !url.endsWith("/")
            ) {
                "$url/"
            } else {
                url
            }
        } catch (e: Exception) {
            url
        }
    }
}
