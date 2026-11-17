package com.velarlabs.velarbrowser.shield

import android.content.Context
import java.io.BufferedReader
import java.io.File
import java.net.URI
import java.util.regex.Pattern

class RulesMatcher private constructor(
    private val hosts: Set<String>,
    private val exceptions: Set<String>,
    private val blockRules: List<Rule>,
    private val exceptionRules: List<Rule>,
    private val genericCss: String,
    private val domainCss: Map<String, String>,
    val version: String
) {
    val isLoaded: Boolean get() = hosts.isNotEmpty()
    val hostCount: Int get() = hosts.size
    val patternCount: Int get() = blockRules.size + exceptionRules.size

    fun shouldBlock(
        url: String,
        topHost: String,
        resourceType: String? = null,
        thirdParty: Boolean = false
    ): Boolean {
        if (!url.startsWith("http://", true) && !url.startsWith("https://", true)) return false
        val host = hostOf(url) ?: return false
        if (suffixMatch(exceptions, host)) return false
        if (suffixMatch(hosts, host)) return true
        val normalizedTop = topHost.lowercase()
        for (rule in exceptionRules) {
            if (rule.matches(url, normalizedTop, resourceType, thirdParty)) return false
        }
        for (rule in blockRules) {
            if (rule.matches(url, normalizedTop, resourceType, thirdParty)) return true
        }
        return false
    }

    fun cosmeticCss(host: String): String {
        if (host.isEmpty()) return genericCss
        val builder = StringBuilder(genericCss)
        for (suffix in suffixes(host.lowercase())) {
            domainCss[suffix]?.let { builder.append(it) }
        }
        return builder.toString()
    }

    private class Rule(
        val kind: Char,
        val literal: String,
        val regexSource: String,
        val thirdParty: Boolean?,
        val types: List<String>,
        val domains: List<String>,
        val excludeDomains: List<String>
    ) {
        @Volatile
        private var pattern: Pattern? = null

        @Volatile
        private var failed: Boolean = false

        fun matches(url: String, topHost: String, resourceType: String?, thirdParty: Boolean): Boolean {
            if (literal.isNotEmpty() && !url.contains(literal, ignoreCase = true)) return false
            if (this.thirdParty != null && this.thirdParty != thirdParty) return false
            if (types.isNotEmpty()) {
                if (resourceType == null) return false
                if (types.none { it.equals(resourceType, ignoreCase = true) }) return false
            }
            if (domains.isNotEmpty() && domains.none { suffixMatch(it, topHost) }) return false
            if (excludeDomains.any { suffixMatch(it, topHost) }) return false
            val compiled = compile() ?: return false
            return try {
                compiled.matcher(url).find()
            } catch (e: Exception) {
                false
            }
        }

        private fun compile(): Pattern? {
            if (failed) return null
            pattern?.let { return it }
            if (regexSource.isEmpty()) {
                failed = true
                return null
            }
            return try {
                Pattern.compile(regexSource, Pattern.CASE_INSENSITIVE).also { pattern = it }
            } catch (e: Exception) {
                failed = true
                null
            }
        }
    }

    companion object {
        fun fromDirectory(path: String): RulesMatcher = load { name ->
            val file = File(path, name)
            if (file.exists()) file.bufferedReader() else null
        }

        fun fromAssets(context: Context, base: String = "filters"): RulesMatcher = load { name ->
            runCatching { context.assets.open("$base/$name").bufferedReader() }.getOrNull()
        }

        private fun load(open: (String) -> BufferedReader?): RulesMatcher {
            val hosts = HashSet<String>()
            open("hosts.txt")?.useLines { lines ->
                lines.forEach { line ->
                    val value = line.trim().lowercase()
                    if (value.isNotEmpty()) hosts.add(value)
                }
            }

            val exceptions = HashSet<String>()
            open("exceptions.txt")?.useLines { lines ->
                lines.forEach { line ->
                    val value = line.trim().lowercase()
                    if (value.isNotEmpty()) exceptions.add(value)
                }
            }

            val blockRules = ArrayList<Rule>()
            val exceptionRules = ArrayList<Rule>()
            open("patterns.tsv")?.useLines { lines ->
                lines.forEach { line ->
                    if (line.isBlank()) return@forEach
                    val parts = line.split('\t', limit = 7)
                    if (parts.size < 3) return@forEach
                    val kind = parts[0].firstOrNull() ?: ' '
                    val literal = parts.getOrElse(1) { "" }
                    val source = parts.getOrElse(2) { "" }
                    if (literal.isEmpty() && source.isEmpty()) return@forEach
                    val thirdParty = when (parts.getOrElse(3) { "" }) {
                        "1" -> true
                        "0" -> false
                        else -> null
                    }
                    val rule = Rule(
                        kind,
                        literal,
                        source,
                        thirdParty,
                        splitList(parts.getOrElse(4) { "" }),
                        splitList(parts.getOrElse(5) { "" }),
                        splitList(parts.getOrElse(6) { "" })
                    )
                    if (kind == 'e') exceptionRules.add(rule) else blockRules.add(rule)
                }
            }

            val genericCss = buildCss(readLines(open("cosmetic_generic.txt")))
            val grouped = HashMap<String, MutableList<String>>()
            open("cosmetic_domains.tsv")?.useLines { lines ->
                lines.forEach { line ->
                    val tab = line.indexOf('\t')
                    if (tab <= 0) return@forEach
                    val domain = line.substring(0, tab).trim().lowercase()
                    val selector = line.substring(tab + 1).trim()
                    if (domain.isEmpty() || selector.isEmpty()) return@forEach
                    grouped.getOrPut(domain) { mutableListOf() }.add(selector)
                }
            }
            val domainCss = HashMap<String, String>(grouped.size)
            for ((domain, selectors) in grouped) {
                val css = buildCss(selectors)
                if (css.isNotEmpty()) domainCss[domain] = css
            }

            var version = "indisponível"
            open("meta.json")?.use { reader ->
                val text = reader.readText()
                Regex("\"generatedAt\"\\s*:\\s*\"([^\"]+)\"").find(text)?.let {
                    version = it.groupValues[1]
                }
            }

            return RulesMatcher(
                hosts, exceptions, blockRules, exceptionRules, genericCss, domainCss, version
            )
        }

        private fun readLines(reader: BufferedReader?): List<String> {
            if (reader == null) return emptyList()
            return reader.useLines { it.toList() }
        }

        private fun splitList(value: String): List<String> =
            value.split(',').map { it.trim() }.filter { it.isNotEmpty() }

        private fun buildCss(selectors: List<String>): String {
            val builder = StringBuilder()
            for (raw in selectors) {
                val value = raw.trim()
                if (value.isEmpty() || value.length > 500) continue
                if (value.contains('{') || value.contains('}') ||
                    value.contains('\n') || value.contains('\r')
                ) continue
                if (value.startsWith('@') || value.startsWith('#')) continue
                builder.append(value).append("{display:none!important}\n")
            }
            return builder.toString()
        }

        private fun hostOf(url: String): String? {
            return try {
                URI(url).host?.lowercase()
            } catch (e: Exception) {
                null
            }
        }

        private fun suffixes(host: String): List<String> {
            val labels = host.split('.').filter { it.isNotEmpty() }
            if (labels.size < 2) return emptyList()
            val result = ArrayList<String>(labels.size - 1)
            for (i in 0 until labels.size - 1) {
                result.add(labels.subList(i, labels.size).joinToString("."))
            }
            return result
        }

        private fun suffixMatch(set: Set<String>, host: String): Boolean {
            if (set.contains(host)) return true
            return suffixes(host).any { set.contains(it) }
        }

        private fun suffixMatch(domain: String, host: String): Boolean {
            val normalized = domain.trim().trimStart('.').lowercase()
            val target = host.lowercase()
            if (normalized.isEmpty() || target.isEmpty()) return false
            return target == normalized || target.endsWith(".$normalized")
        }
    }
}
