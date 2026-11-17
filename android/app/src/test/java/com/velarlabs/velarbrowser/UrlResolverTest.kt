package com.velarlabs.velarbrowser

import com.velarlabs.velarbrowser.core.UrlResolver
import org.junit.Assert.assertEquals
import org.junit.Test

class UrlResolverTest {
    @Test
    fun directDomainGetsHttpsAndSlash() {
        assertEquals("https://example.com/", UrlResolver.resolve("example.com"))
    }

    @Test
    fun directUrlKeepsPath() {
        assertEquals("https://example.com/page", UrlResolver.resolve("https://example.com/page"))
    }

    @Test
    fun searchUsesDefaultTemplate() {
        assertEquals(
            "https://www.google.com/search?q=velar+browser",
            UrlResolver.resolve("velar browser")
        )
    }

    @Test
    fun searchUsesDuckDuckGoTemplate() {
        assertEquals(
            "https://duckduckgo.com/?q=velar+browser",
            UrlResolver.resolve("velar browser", UrlResolver.DUCKDUCKGO)
        )
    }

    @Test
    fun searchWithColonIsNotTreatedAsScheme() {
        assertEquals(
            "https://www.google.com/search?q=site%3Aexample.com",
            UrlResolver.resolve("site:example.com")
        )
    }

    @Test
    fun localhostFallsBackToSearch() {
        assertEquals(
            "https://www.google.com/search?q=localhost",
            UrlResolver.resolve("localhost")
        )
    }

    @Test
    fun upgradeToHttps() {
        assertEquals("https://example.com/x", UrlResolver.upgradeToHttps("http://example.com/x"))
        assertEquals("https://example.com/x", UrlResolver.upgradeToHttps("https://example.com/x"))
    }

    @Test
    fun hostKeyStripsWwwAndValidatesScheme() {
        assertEquals("example.com", UrlResolver.hostKey("https://www.example.com/a"))
        assertEquals("ads.example.com", UrlResolver.hostKey("https://ads.example.com/a"))
        assertEquals("", UrlResolver.hostKey("about:blank"))
        assertEquals("", UrlResolver.hostKey("não é url"))
    }

    @Test
    fun isWebUrlAcceptsHttpOnly() {
        assertEquals(true, UrlResolver.isWebUrl("https://example.com"))
        assertEquals(true, UrlResolver.isWebUrl("http://example.com"))
        assertEquals(false, UrlResolver.isWebUrl("velar://search"))
        assertEquals(false, UrlResolver.isWebUrl(null))
    }
}
