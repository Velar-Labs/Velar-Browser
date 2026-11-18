package com.velarlabs.velarbrowser

import com.velarlabs.velarbrowser.data.Downloads
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class DownloadsTest {
    @Test
    fun strips_forward_path_segments() {
        assertEquals("invoice.apk", Downloads.sanitizeFileName("../../invoice.apk"))
        assertEquals("evil.apk", Downloads.sanitizeFileName("../../../../data/evil.apk"))
    }

    @Test
    fun strips_backslash_path_segments() {
        assertEquals("x.png", Downloads.sanitizeFileName("..\\..\\x.png"))
    }

    @Test
    fun replaces_invalid_characters() {
        assertEquals("a_b_c_d.txt", Downloads.sanitizeFileName("a<b>c:d.txt"))
        assertEquals("q__.txt", Downloads.sanitizeFileName("q\"?.txt"))
    }

    @Test
    fun removes_control_characters_and_trims() {
        assertEquals("ab.txt", Downloads.sanitizeFileName("a\u0000b\u001F.txt"))
        assertEquals("photo", Downloads.sanitizeFileName("photo. "))
    }

    @Test
    fun falls_back_for_empty_or_dot_names() {
        assertEquals("download", Downloads.sanitizeFileName(""))
        assertEquals("download", Downloads.sanitizeFileName(".."))
        assertEquals("download", Downloads.sanitizeFileName("."))
        assertEquals("download", Downloads.sanitizeFileName("..."))
    }

    @Test
    fun keeps_ordinary_names() {
        assertEquals("relatório final.pdf", Downloads.sanitizeFileName("relatório final.pdf"))
        assertEquals("foto (1).png", Downloads.sanitizeFileName("foto (1).png"))
    }

    @Test
    fun shortens_long_names_keeping_the_extension() {
        val result = Downloads.sanitizeFileName("a".repeat(300) + ".zip")
        assertEquals(150, result.length)
        assertTrue(result.endsWith(".zip"))
    }
}
