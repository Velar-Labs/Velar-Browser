package com.velarlabs.velarbrowser.data

import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper

class BrowserDatabase(context: Context) :
    SQLiteOpenHelper(context.applicationContext, "velar.db", null, 1) {

    data class HistoryEntry(val id: Long, val url: String, val title: String, val visitedAt: Long)
    data class Bookmark(val id: Long, val url: String, val title: String, val createdAt: Long)

    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL(
            "CREATE TABLE history (" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT, " +
                "url TEXT NOT NULL, title TEXT, visited_at INTEGER NOT NULL)"
        )
        db.execSQL("CREATE INDEX idx_history_visited ON history(visited_at DESC)")
        db.execSQL(
            "CREATE TABLE bookmarks (" +
                "id INTEGER PRIMARY KEY AUTOINCREMENT, " +
                "url TEXT NOT NULL UNIQUE, title TEXT, created_at INTEGER NOT NULL)"
        )
        db.execSQL(
            "CREATE TABLE site_settings (" +
                "host TEXT PRIMARY KEY, shield_enabled INTEGER NOT NULL)"
        )
    }

    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
    }

    fun addHistory(url: String, title: String?) {
        if (url.isBlank()) return
        val values = ContentValues().apply {
            put("url", url)
            put("title", title ?: "")
            put("visited_at", System.currentTimeMillis())
        }
        val db = writableDatabase
        db.insert("history", null, values)
        db.execSQL(
            "DELETE FROM history WHERE id NOT IN " +
                "(SELECT id FROM history ORDER BY visited_at DESC LIMIT 5000)"
        )
    }

    fun searchHistory(query: String?, limit: Int = 500): List<HistoryEntry> {
        val selection: String?
        val args: Array<String>?
        if (query.isNullOrBlank()) {
            selection = null
            args = null
        } else {
            selection = "url LIKE ? OR title LIKE ?"
            val like = "%${query.trim()}%"
            args = arrayOf(like, like)
        }
        val rows = mutableListOf<HistoryEntry>()
        readableDatabase.query(
            "history",
            arrayOf("id", "url", "title", "visited_at"),
            selection,
            args,
            null,
            null,
            "visited_at DESC",
            limit.toString()
        ).use { cursor ->
            while (cursor.moveToNext()) {
                rows.add(
                    HistoryEntry(
                        cursor.getLong(0),
                        cursor.getString(1),
                        cursor.getString(2) ?: "",
                        cursor.getLong(3)
                    )
                )
            }
        }
        return rows
    }

    fun deleteHistory(id: Long) {
        writableDatabase.delete("history", "id = ?", arrayOf(id.toString()))
    }

    fun clearHistory() {
        writableDatabase.delete("history", null, null)
    }

    fun addBookmark(url: String, title: String?) {
        if (url.isBlank()) return
        val values = ContentValues().apply {
            put("url", url)
            put("title", title ?: url)
            put("created_at", System.currentTimeMillis())
        }
        writableDatabase.insertWithOnConflict(
            "bookmarks", null, values, SQLiteDatabase.CONFLICT_REPLACE
        )
    }

    fun removeBookmark(id: Long) {
        writableDatabase.delete("bookmarks", "id = ?", arrayOf(id.toString()))
    }

    fun removeBookmarkByUrl(url: String) {
        writableDatabase.delete("bookmarks", "url = ?", arrayOf(url))
    }

    fun isBookmarked(url: String): Boolean {
        readableDatabase.query(
            "bookmarks", arrayOf("id"), "url = ?", arrayOf(url), null, null, null, "1"
        ).use { cursor -> return cursor.moveToFirst() }
    }

    fun listBookmarks(query: String? = null, limit: Int = 1000): List<Bookmark> {
        val selection = if (query.isNullOrBlank()) null else "url LIKE ? OR title LIKE ?"
        val args = if (query.isNullOrBlank()) null else {
            val like = "%${query.trim()}%"
            arrayOf(like, like)
        }
        val rows = mutableListOf<Bookmark>()
        readableDatabase.query(
            "bookmarks",
            arrayOf("id", "url", "title", "created_at"),
            selection,
            args,
            null,
            null,
            "created_at DESC",
            limit.toString()
        ).use { cursor ->
            while (cursor.moveToNext()) {
                rows.add(
                    Bookmark(
                        cursor.getLong(0),
                        cursor.getString(1),
                        cursor.getString(2) ?: "",
                        cursor.getLong(3)
                    )
                )
            }
        }
        return rows
    }

    fun getShield(host: String): Boolean? {
        if (host.isBlank()) return null
        readableDatabase.query(
            "site_settings", arrayOf("shield_enabled"), "host = ?", arrayOf(host), null, null, null, "1"
        ).use { cursor ->
            return if (cursor.moveToFirst()) cursor.getInt(0) != 0 else null
        }
    }

    fun setShield(host: String, enabled: Boolean) {
        if (host.isBlank()) return
        val values = ContentValues().apply {
            put("host", host)
            put("shield_enabled", if (enabled) 1 else 0)
        }
        writableDatabase.insertWithOnConflict(
            "site_settings", null, values, SQLiteDatabase.CONFLICT_REPLACE
        )
    }

    fun clearBookmarks() {
        writableDatabase.delete("bookmarks", null, null)
    }
}
