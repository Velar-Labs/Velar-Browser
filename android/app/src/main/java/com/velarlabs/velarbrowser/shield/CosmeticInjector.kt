package com.velarlabs.velarbrowser.shield

import android.webkit.WebView

object CosmeticInjector {
    fun apply(webView: WebView?, css: String) {
        if (webView == null || css.isBlank()) return
        val script = "(function(){var id='velar-shield-css';" +
            "var old=document.getElementById(id);if(old)old.remove();" +
            "var s=document.createElement('style');s.id=id;s.textContent=${quote(css)};" +
            "(document.head||document.documentElement).appendChild(s);})();"
        webView.evaluateJavascript(script, null)
    }

    fun quote(value: String): String {
        val builder = StringBuilder(value.length + 8)
        builder.append('"')
        for (ch in value) {
            when (ch) {
                '\\' -> builder.append("\\\\")
                '"' -> builder.append("\\\"")
                '\n' -> builder.append("\\n")
                '\r' -> builder.append("\\r")
                '\u2028' -> builder.append("\\u2028")
                '\u2029' -> builder.append("\\u2029")
                else -> builder.append(ch)
            }
        }
        builder.append('"')
        return builder.toString()
    }
}
