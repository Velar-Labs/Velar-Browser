package com.velarlabs.velarbrowser.ui

import android.content.Intent
import android.os.Bundle
import android.text.Editable
import android.text.TextWatcher
import android.view.View
import android.widget.Button
import android.widget.EditText
import android.widget.ListView
import android.widget.SimpleAdapter
import android.widget.TextView
import androidx.appcompat.app.AlertDialog
import androidx.appcompat.app.AppCompatActivity
import androidx.appcompat.app.AppCompatDelegate
import com.velarlabs.velarbrowser.R
import com.velarlabs.velarbrowser.data.BrowserDatabase
import com.velarlabs.velarbrowser.data.Prefs

class BookmarksActivity : AppCompatActivity() {
    private lateinit var db: BrowserDatabase
    private lateinit var adapter: SimpleAdapter
    private val rows = ArrayList<HashMap<String, String>>()
    private var entries: List<BrowserDatabase.Bookmark> = emptyList()
    private var query = ""

    override fun onCreate(savedInstanceState: Bundle?) {
        AppCompatDelegate.setDefaultNightMode(Prefs.themeMode(this))
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_list)
        applySystemBarInsets()
        db = BrowserDatabase(this)

        val list = findViewById<ListView>(R.id.list)
        val empty = findViewById<TextView>(R.id.empty)
        empty.setText(R.string.no_bookmarks)
        list.emptyView = empty
        adapter = SimpleAdapter(
            this,
            rows,
            android.R.layout.simple_list_item_2,
            arrayOf("title", "sub"),
            intArrayOf(android.R.id.text1, android.R.id.text2)
        )
        list.adapter = adapter

        list.setOnItemClickListener { _, _, position, _ ->
            entries.getOrNull(position)?.let { open(it.url) }
        }
        list.setOnItemLongClickListener { _, _, position, _ ->
            entries.getOrNull(position)?.let { confirmRemove(it) }
            true
        }

        findViewById<Button>(R.id.clearButton).visibility = View.GONE

        val filter = findViewById<EditText>(R.id.filter)
        filter.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
            override fun afterTextChanged(s: Editable?) {
                query = s?.toString() ?: ""
                reload()
            }
        })

        reload()
    }

    private fun reload() {
        entries = db.listBookmarks(query)
        rows.clear()
        for (bookmark in entries) {
            rows.add(
                hashMapOf(
                    "title" to bookmark.title.ifBlank { bookmark.url },
                    "sub" to bookmark.url
                )
            )
        }
        adapter.notifyDataSetChanged()
    }

    private fun open(url: String) {
        setResult(RESULT_OK, Intent().putExtra("url", url))
        finish()
    }

    private fun confirmRemove(bookmark: BrowserDatabase.Bookmark) {
        AlertDialog.Builder(this)
            .setTitle(R.string.bookmarks)
            .setMessage("Remover \"${bookmark.title.ifBlank { bookmark.url }}\" dos favoritos?")
            .setPositiveButton("Remover") { _, _ ->
                db.removeBookmark(bookmark.id)
                reload()
            }
            .setNegativeButton(android.R.string.cancel, null)
            .show()
    }

    override fun onDestroy() {
        db.close()
        super.onDestroy()
    }
}
