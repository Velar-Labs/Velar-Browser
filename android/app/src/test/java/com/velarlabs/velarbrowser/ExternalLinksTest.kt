package com.velarlabs.velarbrowser

import com.velarlabs.velarbrowser.core.ExternalLinks
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ExternalLinksTest {
    @Test
    fun allows_plain_browsable_intent() {
        assertTrue(ExternalLinks.isAllowedIntentUrl("intent://www.example.com/page#Intent;scheme=https;end"))
    }

    @Test
    fun allows_mailto_and_market() {
        assertTrue(ExternalLinks.isAllowedIntentUrl("intent://send#Intent;scheme=mailto;end"))
        assertTrue(ExternalLinks.isAllowedIntentUrl("intent://details?id=com.app#Intent;scheme=market;end"))
    }

    @Test
    fun rejects_explicit_component() {
        assertFalse(
            ExternalLinks.isAllowedIntentUrl(
                "intent://x/#Intent;scheme=https;component=com.evil/.Steal;end"
            )
        )
    }

    @Test
    fun rejects_explicit_package() {
        assertFalse(
            ExternalLinks.isAllowedIntentUrl(
                "intent://x/#Intent;scheme=https;package=com.evil;end"
            )
        )
    }

    @Test
    fun rejects_launch_flags() {
        assertFalse(
            ExternalLinks.isAllowedIntentUrl(
                "intent://x/#Intent;scheme=https;launchFlags=0x10000000;end"
            )
        )
    }

    @Test
    fun rejects_selector() {
        assertFalse(
            ExternalLinks.isAllowedIntentUrl(
                "intent://x/#Intent;scheme=https;selector=com.evil/.Act;end"
            )
        )
    }

    @Test
    fun rejects_dangerous_target_schemes() {
        assertFalse(ExternalLinks.isAllowedIntentUrl("intent://x/#Intent;scheme=file;end"))
        assertFalse(ExternalLinks.isAllowedIntentUrl("intent://x/#Intent;scheme=javascript;end"))
        assertFalse(ExternalLinks.isAllowedIntentUrl("intent://x/#Intent;scheme=content;end"))
        assertFalse(ExternalLinks.isAllowedIntentUrl("intent://x/#Intent;scheme=data;end"))
    }

    @Test
    fun rejects_intent_without_scheme() {
        assertFalse(ExternalLinks.isAllowedIntentUrl("intent://example.com/"))
        assertFalse(ExternalLinks.isAllowedIntentUrl("intent://example.com/#Intent;end"))
    }

    @Test
    fun ignores_plain_urls() {
        assertFalse(ExternalLinks.isAllowedIntentUrl("https://example.com"))
        assertFalse(ExternalLinks.isAllowedIntentUrl("mailto:teste@example.com"))
    }

    @Test
    fun extra_named_component_is_not_the_component_parameter() {
        assertTrue(
            ExternalLinks.isAllowedIntentUrl(
                "intent://x/#Intent;scheme=https;S.component=text;end"
            )
        )
    }
}
