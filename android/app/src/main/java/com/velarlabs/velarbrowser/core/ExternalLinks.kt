package com.velarlabs.velarbrowser.core

// intent: links ask the OS to launch another app. A page may not pick the exact
// component, the package or hand out URI grants, so only implicit navigations to
// ordinary schemes are accepted.
object ExternalLinks {
    private val allowedIntentSchemes =
        setOf("http", "https", "mailto", "tel", "sms", "geo", "market")

    private val forbiddenIntentKeys =
        setOf("component", "package", "selector", "launchflags", "flags")

    fun isAllowedIntentUrl(raw: String): Boolean {
        if (!raw.startsWith("intent:", ignoreCase = true)) return false
        val params = intentParameters(raw) ?: return false
        val scheme = params.firstOrNull { it.startsWith("scheme=", ignoreCase = true) }
            ?.substringAfter('=')?.trim()?.lowercase()
            ?: return false
        if (scheme !in allowedIntentSchemes) return false
        return params.none { part ->
            forbiddenIntentKeys.any { key -> part.startsWith("$key=", ignoreCase = true) }
        }
    }

    private fun intentParameters(raw: String): List<String>? {
        val index = raw.indexOf("#Intent;", ignoreCase = true)
        if (index < 0) return null
        return raw.substring(index + "#Intent;".length)
            .split(';')
            .map { it.trim() }
            .filter { it.isNotEmpty() }
    }
}
