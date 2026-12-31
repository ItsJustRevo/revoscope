package com.itsjustrevo.revoscope

import android.app.Activity

/** The app's colors. All six match the website and the PC's Dashboard styles. */
internal class Look(val key: String, val title: String, val style: Int, val back: Int, val panel: Int, val line: Int, val text: Int, val muted: Int, val accent: Int, val raised: Int, val dim: Int)

internal object Looks {
    private fun c(v: Long) = v.toInt()
    private fun mix(a: Int, b: Int, part: Float): Int {
        fun ch(shift: Int) = (((a shr shift and 255) + ((b shr shift and 255) - (a shr shift and 255)) * part).toInt()) shl shift
        return (0xFF shl 24) or ch(16) or ch(8) or ch(0)
    }
    private fun scene(key: String, title: String, style: Int, back: Long, panel: Long, text: Long, muted: Long, accent: Long) =
        Look(key, title, style, c(back), c(panel), mix(c(panel), c(muted), 0.25f), c(text), c(muted), c(accent), mix(c(panel), c(muted), 0.15f), mix(c(panel), c(accent), 0.25f))

    val all = listOf(
        scene("event-horizon", "Event Horizon", R.style.App_EventHorizon, 0xFF0A0810, 0xFF191326, 0xFFF6EFE8, 0xFFAAA0BE, 0xFFFFB45C),
        scene("inside-the-chip", "Inside the Chip", R.style.App_Chip, 0xFF090D14, 0xFF151D2D, 0xFFEEF4F8, 0xFF8EA0B4, 0xFF60D6DE),
        scene("reactor", "Reactor", R.style.App_Reactor, 0xFF04121A, 0xFF0C2633, 0xFFEAFAFF, 0xFF82AABA, 0xFF5CE2FF),
        scene("night-city", "Night City", R.style.App_NightCity, 0xFF090D1E, 0xFF181E39, 0xFFF3F2FB, 0xFF969ABC, 0xFFFFCE78),
        scene("instrument-cluster", "Instrument Cluster", R.style.App_Cluster, 0xFF151310, 0xFF2A2622, 0xFFF3EFE8, 0xFFAAA092, 0xFFFF8A4F),
        scene("retro-terminal", "Retro Terminal", R.style.App_Terminal, 0xFF030A05, 0xFF0B1A0F, 0xFFC8FFD0, 0xFF64AA73, 0xFF76FF8C),
    )
    var now = all.first { it.key == "inside-the-chip" }
        private set

    /** Call before super.onCreate, so dialogs and switches get the theme's color too. */
    fun apply(a: Activity) {
        val key = a.getSharedPreferences("look", 0).getString("theme", "inside-the-chip")
        now = all.firstOrNull { it.key == key } ?: all.first { it.key == "inside-the-chip" }
        a.setTheme(now.style)
        PANEL = now.panel; LINE = now.line; TEXT = now.text; MUTED = now.muted; ACCENT = now.accent; RAISED = now.raised; DIM = now.dim
    }

    /** The list in the three-dots menu. */
    fun choose(a: Activity) {
        android.app.AlertDialog.Builder(a).setTitle("Theme").setSingleChoiceItems(all.map { it.title }.toTypedArray(), all.indexOf(now)) { d, i -> d.dismiss(); pick(a, all[i].key) }.setNegativeButton("Cancel", null).show()
    }
    fun pick(a: Activity, key: String) {
        if (key == now.key) return
        a.getSharedPreferences("look", 0).edit().putString("theme", key).apply()
        a.recreate()
    }
}
