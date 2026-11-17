package com.velarlabs.velarbrowser.core

import android.webkit.WebView
import java.util.concurrent.atomic.AtomicInteger

class BrowserTab(
    val id: Long,
    var url: String? = null,
    val isPrivate: Boolean = false
) {
    var webView: WebView? = null
    var title: String = "Nova aba"
    var isHibernated: Boolean = false
    var isLoading: Boolean = false
    var lastFailedUrl: String? = null
    var lastAccess: Long = System.currentTimeMillis()
    val blockedCount = AtomicInteger(0)
}
