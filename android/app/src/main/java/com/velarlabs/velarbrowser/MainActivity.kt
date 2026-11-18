package com.velarlabs.velarbrowser

import android.annotation.SuppressLint
import android.content.Intent
import android.content.SharedPreferences
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.view.inputmethod.InputMethodManager
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebStorage
import android.webkit.WebView
import android.webkit.WebViewClient
import android.webkit.WebViewDatabase
import android.webkit.CookieManager
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.ImageButton
import android.widget.LinearLayout
import android.widget.PopupMenu
import android.widget.ProgressBar
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AlertDialog
import androidx.appcompat.app.AppCompatActivity
import androidx.appcompat.app.AppCompatDelegate
import androidx.appcompat.widget.SwitchCompat
import androidx.webkit.WebViewAssetLoader
import com.velarlabs.velarbrowser.core.BrowserTab
import com.velarlabs.velarbrowser.core.ExternalLinks
import com.velarlabs.velarbrowser.core.TabManager
import com.velarlabs.velarbrowser.core.UrlResolver
import com.velarlabs.velarbrowser.data.BrowserDatabase
import com.velarlabs.velarbrowser.data.Downloads
import com.velarlabs.velarbrowser.data.Prefs
import com.velarlabs.velarbrowser.shield.CosmeticInjector
import com.velarlabs.velarbrowser.shield.RulesMatcher
import com.velarlabs.velarbrowser.shield.ShieldController
import com.velarlabs.velarbrowser.ui.BookmarksActivity
import com.velarlabs.velarbrowser.ui.HistoryActivity
import com.velarlabs.velarbrowser.ui.SettingsActivity
import com.velarlabs.velarbrowser.ui.applySystemBarInsets
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayInputStream

class MainActivity : AppCompatActivity() {
    private lateinit var prefs: SharedPreferences
    private lateinit var db: BrowserDatabase
    private lateinit var shield: ShieldController
    private lateinit var assetLoader: WebViewAssetLoader

    private lateinit var tabScroll: HorizontalScrollView
    private lateinit var tabStrip: LinearLayout
    private lateinit var addressBar: EditText
    private lateinit var shieldCount: TextView
    private lateinit var progress: ProgressBar
    private lateinit var webHost: FrameLayout
    private lateinit var btnBack: ImageButton
    private lateinit var btnForward: ImageButton
    private lateinit var btnReload: ImageButton

    private val tabs = TabManager()
    private val handler = Handler(Looper.getMainLooper())
    private var attached: BrowserTab? = null
    private var lastBlockedUiAt = 0L
    private var lastBackAt = 0L

    private val historyLauncher =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            if (result.resultCode == RESULT_OK) {
                result.data?.getStringExtra("url")?.let { navigateTo(it) }
            }
        }

    private val bookmarksLauncher =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            if (result.resultCode == RESULT_OK) {
                result.data?.getStringExtra("url")?.let { navigateTo(it) }
            }
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        prefs = Prefs.get(this)
        AppCompatDelegate.setDefaultNightMode(Prefs.themeMode(this))
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        applySystemBarInsets()
        bindViews()
        db = BrowserDatabase(this)
        shield = ShieldController(db, prefs)
        assetLoader = WebViewAssetLoader.Builder()
            .addPathHandler("/assets/", WebViewAssetLoader.AssetsPathHandler(this))
            .build()
        wireUi()
        loadFilters()
        openTab(NEWTAB_URL, false)
        handler.postDelayed(hibernateTick, 30_000)
    }

    private fun bindViews() {
        tabScroll = findViewById(R.id.tabScroll)
        tabStrip = findViewById(R.id.tabStrip)
        addressBar = findViewById(R.id.addressBar)
        shieldCount = findViewById(R.id.shieldCount)
        progress = findViewById(R.id.progress)
        webHost = findViewById(R.id.webHost)
        btnBack = findViewById(R.id.btnBack)
        btnForward = findViewById(R.id.btnForward)
        btnReload = findViewById(R.id.btnReload)
    }

    private fun wireUi() {
        addressBar.setOnEditorActionListener { _, actionId, _ ->
            if (actionId == EditorInfo.IME_ACTION_GO || actionId == EditorInfo.IME_ACTION_DONE) {
                submitAddress()
                true
            } else {
                false
            }
        }
        addressBar.setOnFocusChangeListener { _, hasFocus ->
            if (!hasFocus) updateAddress()
        }
        btnBack.setOnClickListener {
            val web = tabs.active?.webView
            if (web != null && web.canGoBack()) web.goBack()
        }
        btnForward.setOnClickListener {
            val web = tabs.active?.webView
            if (web != null && web.canGoForward()) web.goForward()
        }
        btnReload.setOnClickListener { tabs.active?.webView?.reload() }
        findViewById<View>(R.id.shieldBadge).setOnClickListener { showShieldDialog() }
        findViewById<View>(R.id.btnMenu).setOnClickListener { showMenu(it) }
    }

    private fun loadFilters() {
        Thread {
            val loaded = try {
                RulesMatcher.fromAssets(applicationContext)
            } catch (t: Throwable) {
                null
            }
            runOnUiThread {
                if (loaded != null && loaded.isLoaded) {
                    shield.matcher = loaded
                    tabs.active?.let { injectCosmetic(it) }
                    updateShieldUi()
                } else {
                    Toast.makeText(
                        this,
                        "Pacote de filtros indisponível; navegação sem bloqueio",
                        Toast.LENGTH_LONG
                    ).show()
                }
            }
        }.start()
    }

    private fun submitAddress() {
        val value = addressBar.text.toString().trim()
        if (value.isEmpty()) return
        val resolved = if (value.startsWith("http://", true) ||
            value.startsWith("https://", true) ||
            value.startsWith("about:", true)
        ) {
            value
        } else {
            UrlResolver.resolve(value, Prefs.searchTemplate(this))
        }
        navigateTo(resolved)
        addressBar.clearFocus()
        hideKeyboard()
    }

    private fun navigateTo(url: String) {
        var target = url
        if (Prefs.httpsOnly(this) && target.startsWith("http://", true)) {
            target = UrlResolver.upgradeToHttps(target)
        }
        val tab = tabs.active
        if (tab == null) {
            openTab(target, false)
            return
        }
        val web = tab.webView
        if (web == null) {
            tab.url = target
            ensureWebView(tab)
        } else {
            web.loadUrl(target)
        }
        updateAddress()
    }

    private fun openTab(url: String, isPrivate: Boolean) {
        val tab = tabs.create(url, isPrivate)
        selectTab(tab)
    }

    private fun selectTab(tab: BrowserTab) {
        tabs.select(tab)
        tab.lastAccess = System.currentTimeMillis()
        val web = ensureWebView(tab)
        if (attached !== tab) {
            val previous = attached
            previous?.webView?.onPause()
            val previousView = previous?.webView
            if (previousView != null && previousView.parent === webHost) {
                webHost.removeView(previousView)
            }
            attached = tab
            if (web.parent == null) {
                webHost.addView(web, FrameLayout.LayoutParams(MATCH, MATCH))
            }
            web.onResume()
        } else if (web.parent == null) {
            webHost.addView(web, FrameLayout.LayoutParams(MATCH, MATCH))
        }
        renderTabs()
        updateAddress()
        updateNavButtons()
        updateShieldUi()
    }

    private fun ensureWebView(tab: BrowserTab): WebView {
        tab.webView?.let { return it }
        val web = buildWebView(tab)
        tab.webView = web
        tab.isHibernated = false
        web.loadUrl(tab.url ?: NEWTAB_URL)
        return web
    }

    @SuppressLint("SetJavaScriptEnabled")
    private fun buildWebView(tab: BrowserTab): WebView {
        val web = WebView(this)
        web.setBackgroundColor(getColor(R.color.velar_bg))
        web.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            databaseEnabled = true
            javaScriptCanOpenWindowsAutomatically = false
            setSupportMultipleWindows(false)
            mediaPlaybackRequiresUserGesture = false
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            safeBrowsingEnabled = true
            allowFileAccess = false
            allowContentAccess = false
            builtInZoomControls = true
            displayZoomControls = false
            loadWithOverviewMode = true
            useWideViewPort = true
            userAgentString = userAgentString.replace("; wv", "")
        }
        web.webViewClient = VelarClient(tab)
        web.webChromeClient = VelarChrome(tab)
        web.setDownloadListener { url, userAgent, contentDisposition, mimeType, _ ->
            Downloads.enqueue(this, url, userAgent, contentDisposition, mimeType)
        }
        return web
    }

    private fun renderTabs() {
        tabStrip.removeAllViews()
        val activeTab = tabs.active
        for (tab in tabs.tabs) {
            val row = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL
                gravity = Gravity.CENTER_VERTICAL
                setPadding(dp(10), 0, dp(2), 0)
                layoutParams = LinearLayout.LayoutParams(dp(150), MATCH).apply {
                    marginEnd = dp(2)
                }
                background = tabBackground(tab === activeTab)
                setOnClickListener { selectTab(tab) }
            }
            val title = TextView(this).apply {
                text = if (tab.isPrivate) "Privada · ${tab.title}" else tab.title
                textSize = 12f
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
                setTextColor(
                    getColor(
                        if (tab === activeTab) R.color.velar_accent
                        else R.color.velar_text_secondary
                    )
                )
                layoutParams = LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f)
            }
            val close = TextView(this).apply {
                text = "×"
                textSize = 16f
                gravity = Gravity.CENTER
                setTextColor(getColor(R.color.velar_text_secondary))
                setPadding(dp(6), dp(2), dp(6), dp(2))
                contentDescription = getString(R.string.close_tab)
                setOnClickListener { closeTab(tab) }
            }
            row.addView(title)
            row.addView(close)
            tabStrip.addView(row)
        }
        val add = TextView(this).apply {
            text = "+"
            textSize = 20f
            gravity = Gravity.CENTER
            setTextColor(getColor(R.color.velar_accent))
            contentDescription = getString(R.string.new_tab)
            layoutParams = LinearLayout.LayoutParams(dp(40), MATCH)
            setOnClickListener { openTab(NEWTAB_URL, false) }
        }
        tabStrip.addView(add)
        tabScroll.post { tabScroll.fullScroll(View.FOCUS_RIGHT) }
    }

    private fun tabBackground(active: Boolean): GradientDrawable =
        GradientDrawable().apply {
            cornerRadius = dp(8).toFloat()
            setColor(
                if (active) getColor(R.color.velar_tab_active) else Color.TRANSPARENT
            )
        }

    private fun closeTab(tab: BrowserTab) {
        val wasPrivate = tab.isPrivate
        if (attached === tab) {
            attached = null
        }
        tab.webView?.let { web ->
            if (web.parent === webHost) webHost.removeView(web)
            web.stopLoading()
            web.destroy()
        }
        tab.webView = null
        tabs.close(tab)
        if (wasPrivate && !tabs.hasPrivateTabs()) clearPrivateData()
        val next = tabs.active
        if (next == null) {
            openTab(NEWTAB_URL, false)
        } else {
            selectTab(next)
        }
    }

    private fun clearPrivateData() {
        CookieManager.getInstance().removeAllCookies(null)
        CookieManager.getInstance().flush()
        WebStorage.getInstance().deleteAllData()
        WebViewDatabase.getInstance(this).clearFormData()
        WebViewDatabase.getInstance(this).clearHttpAuthUsernamePassword()
        Toast.makeText(this, "Dados de navegação privada apagados", Toast.LENGTH_SHORT).show()
    }

    private fun updateAddress() {
        if (addressBar.hasFocus()) return
        val url = tabs.active?.url
        val text = when {
            url == null -> ""
            isInternal(url) -> ""
            url == "about:blank" -> ""
            else -> url
        }
        addressBar.setText(text)
        addressBar.setSelection(text.length)
    }

    private fun updateNavButtons() {
        val web = tabs.active?.webView
        btnBack.isEnabled = web?.canGoBack() == true
        btnForward.isEnabled = web?.canGoForward() == true
        btnBack.alpha = if (btnBack.isEnabled) 1f else 0.35f
        btnForward.alpha = if (btnForward.isEnabled) 1f else 0.35f
    }

    private fun updateShieldUi() {
        val count = tabs.active?.blockedCount?.get() ?: 0
        shieldCount.text = if (count > 999) "999+" else count.toString()
    }

    private fun requestShieldRefresh() {
        val now = System.currentTimeMillis()
        synchronized(this) {
            if (now - lastBlockedUiAt < 250) return
            lastBlockedUiAt = now
        }
        runOnUiThread { updateShieldUi() }
    }

    private fun injectCosmetic(tab: BrowserTab) {
        val host = UrlResolver.hostKey(tab.url ?: return)
        if (host.isEmpty()) return
        val css = shield.cosmeticCss(host)
        if (css.isNotBlank()) {
            tab.webView?.let { CosmeticInjector.apply(it, css) }
        }
    }

    private fun injectNewTabConfig(view: WebView) {
        val template = CosmeticInjector.quote(Prefs.searchTemplate(this))
        val theme = Prefs.themeValue(this)
        val themeJs = if (theme == "dark" || theme == "light") {
            "document.documentElement.dataset.theme='$theme';"
        } else {
            ""
        }
        val sites = JSONArray()
        for (bookmark in db.listBookmarks(null, 6)) {
            sites.put(
                JSONObject()
                    .put("title", bookmark.title.ifBlank { bookmark.url })
                    .put("url", bookmark.url)
            )
        }
        view.evaluateJavascript(
            themeJs +
                "window.VELAR_SEARCH_TEMPLATE=$template;" +
                "window.VELAR_TOP_SITES=$sites;" +
                "if(window.velarRenderSites)window.velarRenderSites();",
            null
        )
    }

    private fun handleVelar(url: String, tab: BrowserTab) {
        val uri = Uri.parse(url)
        when (uri.host) {
            "search" -> {
                val query = uri.getQueryParameter("q")
                if (!query.isNullOrBlank()) {
                    navigateTo(UrlResolver.resolve(query, Prefs.searchTemplate(this)))
                }
            }
            "retry" -> {
                val failed = tab.lastFailedUrl
                if (failed != null) tab.webView?.loadUrl(failed) else tab.webView?.reload()
            }
            "home" -> tab.webView?.loadUrl(NEWTAB_URL)
        }
    }

    private fun openExternal(url: String): Boolean {
        return try {
            val intent: Intent
            if (url.startsWith("intent:", true)) {
                if (!ExternalLinks.isAllowedIntentUrl(url)) {
                    Toast.makeText(this, "Este link externo não é permitido", Toast.LENGTH_SHORT).show()
                    return true
                }
                intent = Intent.parseUri(url, Intent.URI_INTENT_SCHEME)
                // A page must not choose the receiving component or attach data grants.
                val grants = Intent.FLAG_GRANT_READ_URI_PERMISSION or
                    Intent.FLAG_GRANT_WRITE_URI_PERMISSION or
                    Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION
                if (intent.component != null ||
                    intent.selector != null ||
                    intent.`package` != null ||
                    intent.flags and grants != 0
                ) {
                    Toast.makeText(this, "Este link externo não é permitido", Toast.LENGTH_SHORT).show()
                    return true
                }
                if (intent.action == null) intent.action = Intent.ACTION_VIEW
                intent.addCategory(Intent.CATEGORY_BROWSABLE)
                if (intent.resolveActivity(packageManager) == null) {
                    Toast.makeText(this, "Nenhum app pode abrir este link", Toast.LENGTH_SHORT).show()
                    return true
                }
            } else {
                intent = Intent(Intent.ACTION_VIEW, Uri.parse(url))
            }
            startActivity(intent)
            true
        } catch (e: Exception) {
            Toast.makeText(this, "Nenhum app pode abrir este link", Toast.LENGTH_SHORT).show()
            true
        }
    }

    private fun showShieldDialog() {
        val tab = tabs.active ?: return
        val host = UrlResolver.hostKey(tab.url ?: "")
        val message = buildString {
            append("Bloqueados nesta página: ").append(tab.blockedCount.get()).append('\n')
            append("Bloqueados hoje: ").append(Prefs.blockedToday(this@MainActivity)).append('\n')
            append("Listas: ").append(shield.filterVersion)
        }
        val text = TextView(this).apply {
            this.text = message
            textSize = 14f
            setTextColor(getColor(R.color.velar_text))
            setPadding(0, dp(8), 0, dp(12))
        }
        val toggle = SwitchCompat(this).apply {
            this.text = if (host.isEmpty()) {
                "Escudo ativo por padrão"
            } else {
                "Escudo ativo neste site"
            }
            isChecked = shield.isEnabled(host)
        }
        toggle.setOnCheckedChangeListener { _, checked ->
            shield.setEnabled(host, checked)
            tab.webView?.reload()
            updateShieldUi()
        }
        val container = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(24), dp(8), dp(24), 0)
            addView(text)
            addView(toggle)
        }
        AlertDialog.Builder(this)
            .setTitle(R.string.shield)
            .setView(container)
            .setPositiveButton(R.string.reload) { _, _ -> tab.webView?.reload() }
            .setNegativeButton(android.R.string.cancel, null)
            .show()
    }

    private fun showMenu(anchor: View) {
        val popup = PopupMenu(this, anchor)
        val url = tabs.active?.url
        val bookmarked = url != null && UrlResolver.isWebUrl(url) && db.isBookmarked(url)
        popup.menu.add(0, 1, 0, getString(R.string.new_tab))
        popup.menu.add(0, 2, 1, getString(R.string.new_private_tab))
        popup.menu.add(
            0, 3, 2,
            if (bookmarked) getString(R.string.remove_bookmark) else getString(R.string.add_bookmark)
        )
        popup.menu.add(0, 4, 3, getString(R.string.history))
        popup.menu.add(0, 5, 4, getString(R.string.bookmarks))
        popup.menu.add(0, 7, 5, getString(R.string.downloads))
        popup.menu.add(0, 6, 6, getString(R.string.settings))
        popup.setOnMenuItemClickListener { item ->
            when (item.itemId) {
                1 -> openTab(NEWTAB_URL, false)
                2 -> openTab(NEWTAB_URL, true)
                3 -> toggleBookmark()
                4 -> historyLauncher.launch(Intent(this, HistoryActivity::class.java))
                5 -> bookmarksLauncher.launch(Intent(this, BookmarksActivity::class.java))
                6 -> startActivity(Intent(this, SettingsActivity::class.java))
                7 -> openSystemDownloads()
            }
            true
        }
        popup.show()
    }

    private fun openSystemDownloads() {
        try {
            startActivity(Intent(android.app.DownloadManager.ACTION_VIEW_DOWNLOADS))
        } catch (t: Throwable) {
            Toast.makeText(this, "Downloads abrem pelo app Arquivos", Toast.LENGTH_SHORT).show()
        }
    }

    private fun toggleBookmark() {
        val tab = tabs.active ?: return
        val url = tab.url
        if (url == null || !UrlResolver.isWebUrl(url)) {
            Toast.makeText(this, "Abra uma página para favoritar", Toast.LENGTH_SHORT).show()
            return
        }
        if (db.isBookmarked(url)) {
            db.removeBookmarkByUrl(url)
            Toast.makeText(this, "Removido dos favoritos", Toast.LENGTH_SHORT).show()
        } else {
            db.addBookmark(url, tab.title)
            Toast.makeText(this, "Adicionado aos favoritos", Toast.LENGTH_SHORT).show()
        }
    }

    private val hibernateTick = object : Runnable {
        override fun run() {
            hibernateIdleTabs()
            handler.postDelayed(this, 30_000)
        }
    }

    private fun hibernateIdleTabs() {
        val minutes = Prefs.hibernateMinutes(this)
        if (minutes <= 0) return
        val now = System.currentTimeMillis()
        val cutoff = now - minutes * 60_000L
        for (tab in tabs.tabs) {
            if (tab === tabs.active) continue
            if (tab.webView == null || tab.isLoading || tab.isHibernated) continue
            if (tab.lastAccess > cutoff) continue
            tab.url = tab.webView?.url ?: tab.url
            if (attached === tab) {
                webHost.removeAllViews()
                attached = null
            }
            tab.webView?.stopLoading()
            tab.webView?.destroy()
            tab.webView = null
            tab.isHibernated = true
        }
    }

    @SuppressLint("GestureBackNavigation")
    @Deprecated("Deprecated in Java")
    override fun onBackPressed() {
        val tab = tabs.active
        val web = tab?.webView
        if (web != null && web.canGoBack()) {
            web.goBack()
            return
        }
        if (tabs.tabs.size > 1 && tab != null) {
            closeTab(tab)
            return
        }
        val now = System.currentTimeMillis()
        if (now - lastBackAt < 2000) {
            super.onBackPressed()
            return
        }
        lastBackAt = now
        Toast.makeText(this, "Pressione voltar novamente para sair", Toast.LENGTH_SHORT).show()
    }

    private fun hideKeyboard() {
        val manager = getSystemService(INPUT_METHOD_SERVICE) as? InputMethodManager ?: return
        manager.hideSoftInputFromWindow(addressBar.windowToken, 0)
    }

    private fun dp(value: Int): Int =
        (value * resources.displayMetrics.density).toInt()

    private fun isInternal(url: String): Boolean = url.startsWith(ASSET_BASE)

    private inner class VelarClient(private val tab: BrowserTab) : WebViewClient() {
        override fun shouldInterceptRequest(
            view: WebView,
            request: WebResourceRequest
        ): WebResourceResponse? {
            assetLoader.shouldInterceptRequest(request.url)?.let { return it }
            if (request.isForMainFrame) return null
            val topUrl = tab.url ?: view.url ?: return null
            if (!UrlResolver.isWebUrl(topUrl)) return null
            val topHost = UrlResolver.hostKey(topUrl)
            if (topHost.isEmpty()) return null
            if (!shield.shouldBlock(request.url.toString(), topHost)) return null
            tab.blockedCount.incrementAndGet()
            Prefs.addBlocked(this@MainActivity, 1)
            requestShieldRefresh()
            return WebResourceResponse(
                "text/plain",
                "utf-8",
                403,
                "Blocked by Velar Shields",
                mapOf("Cache-Control" to "no-store"),
                ByteArrayInputStream(ByteArray(0))
            )
        }

        override fun shouldOverrideUrlLoading(
            view: WebView,
            request: WebResourceRequest
        ): Boolean {
            val url = request.url.toString()
            if (url.startsWith("velar://", true)) {
                handleVelar(url, tab)
                return true
            }
            if (url.startsWith("http://", true) && Prefs.httpsOnly(this@MainActivity)) {
                view.loadUrl(UrlResolver.upgradeToHttps(url))
                return true
            }
            if (UrlResolver.isWebUrl(url) ||
                url.startsWith("about:", true) ||
                url.startsWith("data:", true) ||
                url.startsWith("blob:", true)
            ) {
                return false
            }
            return openExternal(url)
        }

        override fun onPageStarted(view: WebView, url: String?, favicon: Bitmap?) {
            tab.url = url
            tab.isLoading = true
            tab.lastAccess = System.currentTimeMillis()
            if (tabs.active === tab) {
                progress.visibility = View.VISIBLE
                progress.progress = 8
                updateAddress()
            }
        }

        override fun onPageFinished(view: WebView, url: String?) {
            tab.isLoading = false
            val current = url ?: tab.url
            if (current != null) tab.url = current
            if (current != null && isInternal(current)) {
                tab.title = "Nova aba"
            } else {
                val title = view.title?.trim()
                if (!title.isNullOrEmpty()) tab.title = title
            }
            if (tabs.active === tab) {
                progress.visibility = View.GONE
                updateAddress()
                updateNavButtons()
            }
            renderTabs()
            if (current != null &&
                !tab.isPrivate &&
                UrlResolver.isWebUrl(current) &&
                !isInternal(current)
            ) {
                db.addHistory(current, view.title ?: current)
            }
            if (current != null) {
                if (isNewTab(current)) {
                    injectNewTabConfig(view)
                } else {
                    injectCosmetic(tab)
                }
            }
        }

        override fun onReceivedError(
            view: WebView,
            request: WebResourceRequest,
            error: WebResourceError
        ) {
            if (!request.isForMainFrame) return
            if (error.errorCode == WebViewClient.ERROR_UNSUPPORTED_SCHEME) return
            val target = request.url.toString()
            if (isInternal(target)) return
            tab.lastFailedUrl = target
            val description = error.description?.toString() ?: "Falha de rede"
            val errorUrl = Uri.parse(ERROR_URL).buildUpon()
                .appendQueryParameter("url", target)
                .appendQueryParameter("code", error.errorCode.toString())
                .appendQueryParameter("msg", description)
                .build()
                .toString()
            view.loadUrl(errorUrl)
        }

        override fun doUpdateVisitedHistory(view: WebView, url: String?, isReload: Boolean) {
            if (tabs.active === tab) updateNavButtons()
        }
    }

    private inner class VelarChrome(private val tab: BrowserTab) : WebChromeClient() {
        override fun onProgressChanged(view: WebView, newProgress: Int) {
            if (tabs.active !== tab) return
            progress.progress = newProgress
            progress.visibility = if (newProgress >= 100) View.GONE else View.VISIBLE
        }

        override fun onReceivedTitle(view: WebView, title: String?) {
            if (isInternal(view.url ?: "")) return
            if (!title.isNullOrBlank()) {
                tab.title = title
                renderTabs()
            }
        }
    }

    override fun onResume() {
        super.onResume()
        tabs.active?.webView?.onResume()
        updateAddress()
        updateNavButtons()
        updateShieldUi()
    }

    override fun onPause() {
        tabs.active?.webView?.onPause()
        super.onPause()
    }

    override fun onDestroy() {
        handler.removeCallbacks(hibernateTick)
        for (tab in tabs.tabs) {
            tab.webView?.destroy()
            tab.webView = null
        }
        db.close()
        super.onDestroy()
    }

    companion object {
        const val ASSET_BASE = "https://appassets.androidplatform.net/assets/"
        const val NEWTAB_URL = ASSET_BASE + "newtab.html"
        const val ERROR_URL = ASSET_BASE + "error.html"
        private const val MATCH = ViewGroup.LayoutParams.MATCH_PARENT

        private fun isNewTab(url: String): Boolean = url.startsWith(NEWTAB_URL)
    }
}
