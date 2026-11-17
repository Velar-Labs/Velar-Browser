package com.velarlabs.velarbrowser.core

class TabManager {
    private val items = mutableListOf<BrowserTab>()
    private var nextId = 1L

    val tabs: List<BrowserTab> get() = items
    var active: BrowserTab? = null
        private set

    fun create(url: String?, isPrivate: Boolean = false): BrowserTab {
        val tab = BrowserTab(nextId++, url, isPrivate)
        items.add(tab)
        active = tab
        return tab
    }

    fun select(tab: BrowserTab) {
        if (!items.contains(tab)) return
        active = tab
        tab.lastAccess = System.currentTimeMillis()
    }

    fun close(tab: BrowserTab): BrowserTab? {
        val index = items.indexOf(tab)
        if (index < 0) return active
        items.removeAt(index)
        if (active === tab) {
            active = if (items.isEmpty()) null else items[minOf(index, items.lastIndex)]
        }
        return active
    }

    fun hasPrivateTabs(): Boolean = items.any { it.isPrivate }
}
