package com.velarlabs.velarbrowser.shield

import android.content.SharedPreferences
import com.velarlabs.velarbrowser.data.BrowserDatabase
import com.velarlabs.velarbrowser.data.Prefs

class ShieldController(
    private val db: BrowserDatabase,
    private val prefs: SharedPreferences
) {
    @Volatile
    var matcher: RulesMatcher? = null

    val filterVersion: String
        get() = matcher?.version ?: "carregando"

    fun isEnabled(host: String): Boolean {
        val key = host.lowercase()
        if (key.isEmpty()) return prefs.getBoolean(Prefs.KEY_SHIELD, true)
        return db.getShield(key) ?: prefs.getBoolean(Prefs.KEY_SHIELD, true)
    }

    fun setEnabled(host: String, enabled: Boolean) {
        val key = host.lowercase()
        if (key.isEmpty()) {
            prefs.edit().putBoolean(Prefs.KEY_SHIELD, enabled).apply()
        } else {
            db.setShield(key, enabled)
        }
    }

    fun shouldBlock(url: String, topHost: String): Boolean {
        val current = matcher ?: return false
        if (!current.isLoaded) return false
        if (!isEnabled(topHost)) return false
        return current.shouldBlock(url, topHost)
    }

    fun cosmeticCss(host: String): String {
        val current = matcher ?: return ""
        if (!isEnabled(host)) return ""
        return current.cosmeticCss(host)
    }
}
