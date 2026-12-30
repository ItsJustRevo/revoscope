package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.content.res.ColorStateList
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Space
import android.widget.TextView

/** The More tab: quick buttons for the PC on top, then a tile for each page. */
class MorePage(private val a: MainActivity) {
    private var state = "?"
    private val unlock = button("Unlock", R.drawable.go_unlock) { if (state == "locked") a.locker { l, p -> l.unlock(p) { a.reask() } } else a.open(UnlockPage(a)) }
    private val lock = button("Lock", R.drawable.go_lock) { a.change("power", "lock", "Lock the PC?") { a.reask() } }
    private val sleep = button("Sleep", R.drawable.go_sleep) {
        AlertDialog.Builder(a).setTitle("Sleep").setMessage("The PC goes to sleep with your programs open. This app can't reach it or wake it until someone uses the PC.")
            .setPositiveButton("Sleep") { _, _ -> a.change("power", "sleep", "Sleep the PC?") {} }.setNegativeButton("Cancel", null).show()
    }
    private val power = button("Power", R.drawable.go_power) { a.open(powerPage(a)) }.apply { contentDescription = "Power: Restart or Shut Down" }

    val view: View = ScrollView(a).apply {
        val c = a.column().apply { setPadding(a.dp(16), a.dp(4), a.dp(16), a.dp(16)) }
        c.addView(line(listOf(unlock, lock, sleep, power), 4))
        c.addView(line(pages(a).filter { it.group in listOf("Sound", "Display", "Mouse", "Keyboard") }.map { e -> face(e.icon, e.name, ACCENT, 14f).apply { contentDescription = "${e.name}. ${e.about}"; setOnClickListener { e.go() } } }, 4))   // on top, because they are used in the middle of a game
        val groups = pages(a).filter { it.group !in listOf("Power", "Sound", "Display", "Mouse", "Keyboard") }.groupBy { it.group }.toList()
        var i = 0
        while (i < groups.size) {   // sideways two small groups share a row, and a big one gets six across
            val g = groups[i++]; val next = groups.getOrNull(i)
            if (a.wide() && g.second.size <= 3 && next != null && next.second.size <= 3) { i++; c.addView(line(listOf(block(g, 3), block(next, 3)), 2)) }
            else c.addView(block(g, if (a.wide()) 6 else 3))
        }
        c.addView(a.row().apply {   // wide, under the tiles, so the rows of three stay full
            gravity = Gravity.CENTER; minimumHeight = a.dp(48); a.press(this, a.box(PANEL, 16, LINE)); setOnClickListener { a.discord() }
            addView(ImageView(a).apply { setImageResource(R.drawable.go_chat); imageTintList = ColorStateList.valueOf(ACCENT) }, LinearLayout.LayoutParams(a.dp(22), a.dp(22)))
            addView(a.label(14f, TEXT, true).apply { text = "Join the RevoScope Discord"; setPadding(a.dp(10), 0, 0, 0) })
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = a.dp(4) })
        c.addView(a.row().apply {
            gravity = Gravity.CENTER; minimumHeight = a.dp(48); a.press(this, a.box(PANEL, 16, LINE)); setOnClickListener { a.askExit() }
            addView(ImageView(a).apply { setImageResource(R.drawable.go_exit); imageTintList = ColorStateList.valueOf(HOT) }, LinearLayout.LayoutParams(a.dp(22), a.dp(22)))
            addView(a.label(14f, TEXT, true).apply { text = "Exit RevoScope"; setPadding(a.dp(10), 0, 0, 0) })
        }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = a.dp(8) })
        c.addView(a.label(14f, MUTED).apply { text = "Tap any reading on Live or Sensors to see its history."; setPadding(a.dp(4), a.dp(8), a.dp(4), 0) })
        addView(c)
    }

    private fun block(g: Pair<String, List<Entry>>, across: Int) = a.column().apply {
        addView(a.label(13f, MUTED, true).apply { text = g.first; isAccessibilityHeading = true; setPadding(a.dp(4), a.dp(8), 0, a.dp(6)) })
        g.second.map { tile(it) }.chunked(across).forEach { addView(line(it, across)) }
    }
    /** Lights up Unlock while the PC is locked. */
    fun locked(s: String) {
        if (s == state) return
        state = s
        val on = s == "locked"; val ink = if (on) 0xFF1B1206.toInt() else TEXT
        a.press(unlock, a.box(if (on) ACCENT else PANEL, 16, if (s == "setup") ACCENT else LINE))
        (unlock.getChildAt(0) as ImageView).imageTintList = ColorStateList.valueOf(ink); (unlock.getChildAt(1) as TextView).setTextColor(ink)
        lock.isEnabled = !on; lock.alpha = if (on) 0.45f else 1f
    }

    private fun line(l: List<View>, across: Int) = a.row().apply {
        for (i in 0 until across) addView(l.getOrNull(i) ?: Space(a), LinearLayout.LayoutParams(0, MATCH_PARENT, 1f).apply { if (i > 0) marginStart = a.dp(8) })
        layoutParams = LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = a.dp(8) }
    }
    private fun face(icon: Int, name: String, color: Int, size: Float) = a.column().apply {
        gravity = Gravity.CENTER; setPadding(a.dp(6), a.dp(10), a.dp(6), a.dp(10)); a.press(this, a.box(PANEL, 16, LINE))
        addView(ImageView(a).apply { setImageResource(icon); imageTintList = ColorStateList.valueOf(color) }, LinearLayout.LayoutParams(a.dp(24), a.dp(24)))
        addView(a.label(size, TEXT, true).apply { text = name; gravity = Gravity.CENTER; maxLines = 2; setPadding(0, a.dp(6), 0, 0) }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
    }
    private fun button(name: String, icon: Int, go: () -> Unit) = face(icon, name, TEXT, 14f).apply { setOnClickListener { go() } }
    private fun tile(e: Entry) = face(e.icon, e.name, ACCENT, 13f).apply { contentDescription = "${e.name}. ${e.about}"; setOnClickListener { e.go() } }
}
