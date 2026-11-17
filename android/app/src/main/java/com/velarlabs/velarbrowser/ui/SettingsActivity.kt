package com.velarlabs.velarbrowser.ui

import android.content.SharedPreferences
import android.os.Bundle
import android.view.View
import android.webkit.CookieManager
import android.webkit.WebStorage
import android.webkit.WebView
import android.webkit.WebViewDatabase
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.Spinner
import android.widget.TextView
import android.widget.Toast
import androidx.appcompat.app.AlertDialog
import androidx.appcompat.app.AppCompatActivity
import androidx.appcompat.app.AppCompatDelegate
import androidx.appcompat.widget.SwitchCompat
import com.velarlabs.velarbrowser.BuildConfig
import com.velarlabs.velarbrowser.R
import com.velarlabs.velarbrowser.data.BrowserDatabase
import com.velarlabs.velarbrowser.data.Prefs

class SettingsActivity : AppCompatActivity() {
    private lateinit var prefs: SharedPreferences
    private lateinit var db: BrowserDatabase

    private val themeValues = arrayOf("system", "light", "dark")
    private val themeLabels = arrayOf("Seguir o sistema", "Claro", "Escuro")
    private val searchValues = arrayOf("google", "duckduckgo", "bing")
    private val searchLabels = arrayOf("Google", "DuckDuckGo", "Bing")
    private val hibernateValues = intArrayOf(0, 5, 15, 30, 60)
    private val hibernateLabels = arrayOf("Nunca", "5 minutos", "15 minutos", "30 minutos", "60 minutos")

    override fun onCreate(savedInstanceState: Bundle?) {
        AppCompatDelegate.setDefaultNightMode(Prefs.themeMode(this))
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_settings)
        applySystemBarInsets()
        prefs = Prefs.get(this)
        db = BrowserDatabase(this)
        setupTheme()
        setupSearch()
        setupHibernate()
        setupSwitches()
        setupClearData()
        showAbout()
    }

    private fun setupTheme() {
        val spinner = findViewById<Spinner>(R.id.themeSpinner)
        spinner.adapter = spinnerAdapter(themeLabels)
        spinner.setSelection(themeValues.indexOf(Prefs.themeValue(this)).coerceAtLeast(0))
        spinner.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onItemSelected(
                parent: AdapterView<*>?, view: View?, position: Int, id: Long
            ) {
                prefs.edit().putString(Prefs.KEY_THEME, themeValues[position]).apply()
                AppCompatDelegate.setDefaultNightMode(modeFor(themeValues[position]))
            }

            override fun onNothingSelected(parent: AdapterView<*>?) {}
        }
    }

    private fun setupSearch() {
        val spinner = findViewById<Spinner>(R.id.searchSpinner)
        spinner.adapter = spinnerAdapter(searchLabels)
        spinner.setSelection(searchValues.indexOf(Prefs.searchEngine(this)).coerceAtLeast(0))
        spinner.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onItemSelected(
                parent: AdapterView<*>?, view: View?, position: Int, id: Long
            ) {
                prefs.edit().putString(Prefs.KEY_SEARCH, searchValues[position]).apply()
            }

            override fun onNothingSelected(parent: AdapterView<*>?) {}
        }
    }

    private fun setupHibernate() {
        val spinner = findViewById<Spinner>(R.id.hibernateSpinner)
        spinner.adapter = spinnerAdapter(hibernateLabels)
        val current = Prefs.hibernateMinutes(this)
        spinner.setSelection(hibernateValues.indexOf(current).coerceAtLeast(0))
        spinner.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onItemSelected(
                parent: AdapterView<*>?, view: View?, position: Int, id: Long
            ) {
                prefs.edit().putInt(Prefs.KEY_HIBERNATE, hibernateValues[position]).apply()
            }

            override fun onNothingSelected(parent: AdapterView<*>?) {}
        }
    }

    private fun setupSwitches() {
        val shieldSwitch = findViewById<SwitchCompat>(R.id.shieldSwitch)
        shieldSwitch.isChecked = Prefs.shieldDefault(this)
        shieldSwitch.setOnCheckedChangeListener { _, checked ->
            prefs.edit().putBoolean(Prefs.KEY_SHIELD, checked).apply()
        }

        val httpsSwitch = findViewById<SwitchCompat>(R.id.httpsSwitch)
        httpsSwitch.isChecked = Prefs.httpsOnly(this)
        httpsSwitch.setOnCheckedChangeListener { _, checked ->
            prefs.edit().putBoolean(Prefs.KEY_HTTPS, checked).apply()
        }
    }

    private fun setupClearData() {
        findViewById<Button>(R.id.clearData).setOnClickListener {
            val options = arrayOf("Histórico", "Favoritos", "Cookies e cache")
            val checked = booleanArrayOf(true, false, true)
            AlertDialog.Builder(this)
                .setTitle(R.string.clear_data)
                .setMultiChoiceItems(options, checked) { _, which, isChecked ->
                    checked[which] = isChecked
                }
                .setPositiveButton(R.string.clear) { _, _ ->
                    if (checked[0]) db.clearHistory()
                    if (checked[1]) db.clearBookmarks()
                    if (checked[2]) clearCookiesAndCache()
                    Toast.makeText(this, "Dados apagados", Toast.LENGTH_SHORT).show()
                }
                .setNegativeButton(android.R.string.cancel, null)
                .show()
        }
    }

    private fun clearCookiesAndCache() {
        CookieManager.getInstance().removeAllCookies(null)
        CookieManager.getInstance().flush()
        WebStorage.getInstance().deleteAllData()
        WebViewDatabase.getInstance(this).clearFormData()
        WebViewDatabase.getInstance(this).clearHttpAuthUsernamePassword()
        val probe = WebView(this)
        probe.clearCache(true)
        probe.clearHistory()
        probe.destroy()
    }

    private fun showAbout() {
        val meta = try {
            assets.open("filters/meta.json").bufferedReader().use { it.readText() }
        } catch (e: Exception) {
            ""
        }
        val filterVersion = Regex("\"generatedAt\"\\s*:\\s*\"([^\"]+)\"")
            .find(meta)?.groupValues?.get(1) ?: "indisponível"
        findViewById<TextView>(R.id.aboutText).text = buildString {
            append("Velar Browser ").append(BuildConfig.VERSION_NAME).append('\n')
            append("Listas de filtros: ").append(filterVersion).append('\n')
            append("Motor: Android WebView · bloqueio de anúncios e rastreadores")
        }
    }

    private fun spinnerAdapter(labels: Array<String>): ArrayAdapter<String> =
        ArrayAdapter(this, android.R.layout.simple_spinner_item, labels).apply {
            setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item)
        }

    private fun modeFor(value: String): Int = when (value) {
        "light" -> AppCompatDelegate.MODE_NIGHT_NO
        "dark" -> AppCompatDelegate.MODE_NIGHT_YES
        else -> AppCompatDelegate.MODE_NIGHT_FOLLOW_SYSTEM
    }

    override fun onDestroy() {
        db.close()
        super.onDestroy()
    }
}
