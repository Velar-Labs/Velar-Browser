package com.velarlabs.velarbrowser.data

import android.content.Context
import android.content.SharedPreferences
import androidx.appcompat.app.AppCompatDelegate
import com.velarlabs.velarbrowser.core.UrlResolver
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

object Prefs {
    const val NAME = "velar"
    const val KEY_THEME = "theme"
    const val KEY_SEARCH = "search"
    const val KEY_SHIELD = "shield"
    const val KEY_HTTPS = "https_only"
    const val KEY_HIBERNATE = "hibernate_minutes"

    private const val KEY_BLOCKED_DAY = "blocked_day"
    private const val KEY_BLOCKED_COUNT = "blocked_count"

    fun get(context: Context): SharedPreferences =
        context.getSharedPreferences(NAME, Context.MODE_PRIVATE)

    fun themeMode(context: Context): Int = when (get(context).getString(KEY_THEME, "system")) {
        "light" -> AppCompatDelegate.MODE_NIGHT_NO
        "dark" -> AppCompatDelegate.MODE_NIGHT_YES
        else -> AppCompatDelegate.MODE_NIGHT_FOLLOW_SYSTEM
    }

    fun themeValue(context: Context): String = get(context).getString(KEY_THEME, "system") ?: "system"

    fun searchEngine(context: Context): String = get(context).getString(KEY_SEARCH, "google") ?: "google"

    fun searchTemplate(context: Context): String = UrlResolver.templateFor(searchEngine(context))

    fun shieldDefault(context: Context): Boolean = get(context).getBoolean(KEY_SHIELD, true)

    fun httpsOnly(context: Context): Boolean = get(context).getBoolean(KEY_HTTPS, true)

    fun hibernateMinutes(context: Context): Int = get(context).getInt(KEY_HIBERNATE, 15)

    fun addBlocked(context: Context, count: Int) {
        if (count <= 0) return
        val prefs = get(context)
        val today = dayStamp()
        val storedDay = prefs.getString(KEY_BLOCKED_DAY, null)
        val current = if (storedDay == today) prefs.getLong(KEY_BLOCKED_COUNT, 0) else 0L
        prefs.edit()
            .putString(KEY_BLOCKED_DAY, today)
            .putLong(KEY_BLOCKED_COUNT, current + count)
            .apply()
    }

    fun blockedToday(context: Context): Long {
        val prefs = get(context)
        return if (prefs.getString(KEY_BLOCKED_DAY, null) == dayStamp()) {
            prefs.getLong(KEY_BLOCKED_COUNT, 0)
        } else {
            0L
        }
    }

    private fun dayStamp(): String =
        SimpleDateFormat("yyyy-MM-dd", Locale.US).format(Date())
}
