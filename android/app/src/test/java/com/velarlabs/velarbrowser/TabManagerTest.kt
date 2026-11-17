package com.velarlabs.velarbrowser

import com.velarlabs.velarbrowser.core.TabManager
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class TabManagerTest {
    @Test
    fun createSelectAndClose() {
        val manager = TabManager()
        val first = manager.create("https://a.example", false)
        val second = manager.create("https://b.example", true)
        assertEquals(second, manager.active)
        assertTrue(manager.hasPrivateTabs())

        manager.select(first)
        assertEquals(first, manager.active)

        manager.close(first)
        assertEquals(second, manager.active)

        manager.close(second)
        assertNull(manager.active)
        assertFalse(manager.hasPrivateTabs())
    }

    @Test
    fun closingInactiveTabKeepsActive() {
        val manager = TabManager()
        val first = manager.create("https://a.example")
        val second = manager.create("https://b.example")
        manager.select(second)
        manager.close(first)
        assertEquals(second, manager.active)
        assertEquals(1, manager.tabs.size)
    }
}
