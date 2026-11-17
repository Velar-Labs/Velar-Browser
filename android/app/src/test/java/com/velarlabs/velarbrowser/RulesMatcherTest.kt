package com.velarlabs.velarbrowser

import com.velarlabs.velarbrowser.shield.RulesMatcher
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class RulesMatcherTest {
    private val matcher = RulesMatcher.fromDirectory("src/test/resources/fixture-pack")

    @Test
    fun hostRulesBlock() {
        assertTrue(matcher.shouldBlock("https://ads.example.com/banner.js", "example.org"))
        assertTrue(matcher.shouldBlock("https://sub.ads.example.com/banner.js", "example.org"))
    }

    @Test
    fun exceptionsAllow() {
        assertFalse(matcher.shouldBlock("https://good.example.com/x.js", "good.example.com"))
        assertFalse(matcher.shouldBlock("https://other.example.net/x.js", "example.org"))
    }

    @Test
    fun pathRuleBlocksOnlyMatchingPath() {
        assertTrue(matcher.shouldBlock("https://example.com/path/ad.js", "example.com"))
        assertFalse(matcher.shouldBlock("https://example.com/path/ok.js", "example.com"))
    }

    @Test
    fun cosmeticIncludesGenericAndDomainRules() {
        val css = matcher.cosmeticCss("example.com")
        assertTrue(css.contains(".generic-ad"))
        assertTrue(css.contains(".ad-banner"))
        val sub = matcher.cosmeticCss("sub.example.com")
        assertTrue(sub.contains(".ad-banner"))
        val other = matcher.cosmeticCss("other.org")
        assertTrue(other.contains(".generic-ad"))
        assertFalse(other.contains(".ad-banner"))
    }

    @Test
    fun metadataIsLoaded() {
        assertTrue(matcher.isLoaded)
        assertEquals(2, matcher.hostCount)
        assertEquals(1, matcher.patternCount)
        assertEquals("2026-11-16T13:41:51.941Z", matcher.version)
    }

    @Test
    fun nonHttpIsNeverBlocked() {
        assertFalse(matcher.shouldBlock("data:text/plain,hello", "example.com"))
        assertFalse(matcher.shouldBlock("about:blank", "example.com"))
    }
}
