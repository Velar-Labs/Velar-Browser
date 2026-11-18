package com.velarlabs.velarbrowser.data

import android.app.DownloadManager
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.webkit.CookieManager
import android.webkit.URLUtil
import android.widget.Toast
import androidx.core.content.ContextCompat

object Downloads {
    fun enqueue(
        context: Context,
        url: String,
        userAgent: String?,
        contentDisposition: String?,
        mimeType: String?
    ): Boolean {
        if (!url.startsWith("http://", true) && !url.startsWith("https://", true)) {
            Toast.makeText(context, "Download não suportado", Toast.LENGTH_SHORT).show()
            return false
        }
        val fileName = resolveFileName(url, contentDisposition, mimeType)
        return try {
            val request = DownloadManager.Request(Uri.parse(url))
            request.setMimeType(mimeType)
            request.setTitle(fileName)
            request.setDescription("Velar Browser")
            request.setNotificationVisibility(
                DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED
            )
            if (!userAgent.isNullOrBlank()) {
                request.addRequestHeader("User-Agent", userAgent)
            }
            CookieManager.getInstance().getCookie(url)?.let {
                request.addRequestHeader("Cookie", it)
            }
            val canUsePublicDir = Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q ||
                ContextCompat.checkSelfPermission(
                    context, android.Manifest.permission.WRITE_EXTERNAL_STORAGE
                ) == PackageManager.PERMISSION_GRANTED
            if (canUsePublicDir) {
                request.setDestinationInExternalPublicDir(
                    Environment.DIRECTORY_DOWNLOADS, fileName
                )
            } else {
                request.setDestinationInExternalFilesDir(
                    context, Environment.DIRECTORY_DOWNLOADS, fileName
                )
            }
            val manager = context.getSystemService(Context.DOWNLOAD_SERVICE) as DownloadManager
            manager.enqueue(request)
            Toast.makeText(context, "Baixando: $fileName", Toast.LENGTH_SHORT).show()
            true
        } catch (t: Throwable) {
            Toast.makeText(
                context, "Não foi possível iniciar o download", Toast.LENGTH_LONG
            ).show()
            false
        }
    }

    private fun resolveFileName(url: String, contentDisposition: String?, mimeType: String?): String {
        val fromHeader = contentDisposition?.let {
            Regex("filename=\"?([^\";]+)\"?", RegexOption.IGNORE_CASE)
                .find(it)?.groupValues?.getOrNull(1)
        }
        val name = if (!fromHeader.isNullOrBlank()) {
            fromHeader
        } else {
            val pathName = Uri.parse(url).lastPathSegment
            if (!pathName.isNullOrBlank() && pathName.contains('.')) pathName
            else URLUtil.guessFileName(url, contentDisposition, mimeType)
        }
        return sanitizeFileName(name)
    }

    // The server picks this name, so it must not be able to escape the Downloads
    // folder or create hidden/unusual files.
    internal fun sanitizeFileName(raw: String): String {
        var name = raw.replace('\\', '/').substringAfterLast('/')
        name = name.replace(Regex("[\\u0000-\\u001F\\u007F]"), "")
        name = name.replace(Regex("[<>:\"|?*]"), "_")
        name = name.trim().trimEnd('.', ' ')
        if (name.isEmpty() || name == "." || name == "..") return "download"
        if (name.length > 150) {
            val dot = name.lastIndexOf('.')
            val extension = if (dot > 0 && name.length - dot <= 12) name.substring(dot) else ""
            name = name.substring(0, 150 - extension.length).trimEnd('.', ' ') + extension
        }
        return name
    }
}
