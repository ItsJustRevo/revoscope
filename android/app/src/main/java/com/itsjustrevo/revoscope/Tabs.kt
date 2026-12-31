package com.itsjustrevo.revoscope

import android.view.View
import android.widget.LinearLayout
import org.json.JSONObject

/** A view the app already has, shown as its own page under More. */
internal class HeldPage(a: MainActivity, title: String, override val view: View, q: JSONObject?, private val readings: (Snap) -> Unit = {}) : Page(a, title) {
    init { ask = q; view.visibility = View.VISIBLE }
    override fun show(o: JSONObject) {}
    override fun snap(s: Snap) = readings(s)
}

/** The Reports tab: start or stop a capture on top, the PC's game reports below. */
internal class ReportsTab(private val a: MainActivity) {
    private val capture = CapturePage(a)
    private val list = ListPage(a, "Game Reports", "reports", listOf("All" to 0, "Sessions" to 1, "Captures" to 2))
    private var capturing = false
    val view: View = list.view.let { page ->
        val top = a.column().apply { setPadding(a.dp(16), a.dp(4), a.dp(16), a.dp(8)) }
        val (banner, button, time, note) = capture.header()
        top.addView(banner); top.addView(button, LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, a.dp(56))); top.addView(time); top.addView(note)
        top.addView(a.label(14f, MUTED).apply { text = "Auto-save settings"; minimumHeight = a.dp(40); gravity = android.view.Gravity.CENTER; a.press(this, a.box(0, 8)); setOnClickListener { a.open(CapturePage(a)) } })
        if (!a.wide()) { (page as LinearLayout).addView(top, 0); page }
        else a.row().apply {   // sideways: capture on the left, the reports beside it
            addView(android.widget.ScrollView(a).apply { addView(top) }, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f))
            addView(page, LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1.6f))
        }
    }
    fun ask(): JSONObject? = list.ask ?: capture.ask
    fun refresh() = list.reload()
    fun got(q: JSONObject, o: JSONObject?, bad: String) {
        capture.got(q, o, bad); list.got(q, o, bad)
        val c = o?.optJSONObject("data")?.optJSONObject("capture") ?: return
        val on = c.optBoolean("on")
        if (capturing && !on) view.postDelayed({ refresh() }, 4000)   // the PC needs a moment to write the report
        capturing = on
    }
}