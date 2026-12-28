package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.content.res.ColorStateList
import android.graphics.Color
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView
import org.json.JSONObject

/** Starts the PC's own tests and follows them. The tests run on the PC, so closing the phone app doesn't stop them. */
class TestsPage(private val a: MainActivity, private val order: (JSONObject) -> Unit) {
    private val list = a.column().apply { setPadding(a.dp(16), 0, a.dp(16), a.dp(24)) }
    val view = ScrollView(a).apply { addView(list) }
    private val banner = a.label(15f, TEXT).apply { background = a.box(PANEL, 12, ACCENT); setPadding(a.dp(16), a.dp(12), a.dp(16), a.dp(12)); accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE; visibility = View.GONE }
    private var state: JSONObject? = null
    private var online = false
    private var waiting = false

    private inner class TestCard(val id: String, title: String, about: String, val start: String, val stop: String) {
        val button = a.label(16f, TEXT, true).apply { gravity = Gravity.CENTER; setOnClickListener { tapped(this@TestCard) } }
        val note = a.label(15f, ACCENT).apply { setPadding(0, a.dp(12), 0, 0) }
        val bar = ProgressBar(a, null, android.R.attr.progressBarStyleHorizontal).apply { max = 1000; progressTintList = ColorStateList.valueOf(ACCENT); indeterminateTintList = ColorStateList.valueOf(ACCENT) }
        val whenRun = a.label(13f, MUTED).apply { setPadding(0, a.dp(12), 0, 0) }
        val summary = a.label(15f, TEXT).apply { setPadding(0, a.dp(8), 0, 0) }
        val rows = a.column()
        var shown = ""

        init {
            val box = a.column().apply { background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(16)) }
            box.addView(a.label(17f, TEXT, true).apply { text = title })
            box.addView(a.label(14f, MUTED).apply { text = about; setPadding(0, a.dp(4), 0, 0) })
            box.addView(button, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(48)).apply { topMargin = a.dp(12) })
            for (v in listOf(note, bar, whenRun, summary, rows)) box.addView(v, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            list.addView(box, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = a.dp(12) })
        }

        fun show(run: String) {
            val me = run == id
            val can = online && state != null && !waiting && (run == "" || me && stop != "")
            button.text = if (me) stop.ifEmpty { "Running..." } else start
            button.isEnabled = can
            a.press(button, a.box(if (me) 0xFF4A3218.toInt() else Color.TRANSPARENT, 12, if (can) ACCENT else LINE))
            button.isClickable = can
            button.setTextColor(if (can) TEXT else MUTED)
            val s = state
            note.show(if (me) s?.optString("note") ?: "" else "")
            bar.visibility = if (me) View.VISIBLE else View.GONE
            val part = s?.optDouble("part", -1.0) ?: -1.0
            bar.isIndeterminate = part < 0
            if (part >= 0) bar.progress = (part * 1000).toInt()
            val t = s?.optJSONArray("tests")?.let { l -> (0 until l.length()).map { l.getJSONObject(it) }.firstOrNull { it.optString("id") == id } } ?: return
            whenRun.show(t.optString("when").let { if (it == "") "" else "Last run $it" })
            summary.show(t.optString("summary"))
            val r = t.getJSONArray("rows")
            if (r.toString() == shown) return
            shown = r.toString(); rows.removeAllViews()
            for (i in 0 until r.length()) r.getJSONArray(i).let { x -> line(x.getString(0), x.getString(1), x.getString(2), x.getInt(3)) }
        }

        private fun line(name: String, verdict: String, detail: String, level: Int) {
            val c = a.column().apply { setPadding(0, a.dp(12), 0, 0) }
            c.addView(a.row().apply {
                addView(a.label(15f, TEXT).apply { text = name }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                addView(a.label(15f, when (level) { 0 -> GOOD; 1, 4 -> ACCENT; 2 -> HOT; else -> MUTED }, true).apply { text = verdict; fontFeatureSettings = "tnum" }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = a.dp(12) })
            })
            if (detail != "") c.addView(a.label(13f, MUTED).apply { text = detail; setPadding(0, a.dp(2), 0, 0) })
            rows.addView(c)
        }
    }

    private val cards: List<TestCard>

    init {
        list.addView(banner, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = a.dp(12) })
        cards = listOf(
            TestCard("checkup", "PC Checkup", "Finds speed this PC is losing. It only looks and changes nothing.", "Run Checkup", ""),
            TestCard("score", "Performance Score", "How fast this PC is. The PC is busy for under a minute.", "Run Test", "Stop After This Step"),
            TestCard("winsat", "Windows Score", "Windows' own test, from 1.0 to 9.9. It takes about 90 seconds, and Windows asks for permission on the PC first.", "Run Windows Test", ""),
            TestCard("stability", "Stability Test", "Finds a core that makes mistakes at its highest clock.", "Start Test", "Stop Test"))
        draw()
    }

    private fun TextView.show(t: String) { if (text.toString() != t) text = t; visibility = if (t == "") View.GONE else View.VISIBLE }

    fun connected(on: Boolean) { if (online == on) return; online = on; if (!on) waiting = false; draw() }
    fun clear() { state = null; waiting = false; banner.show(""); draw() }

    fun got(s: JSONObject?, bad: String) {
        waiting = false
        if (s != null) state = s else if (bad != "test") state = null
        banner.show(if (s != null) "" else when (bad) {
            "app" -> "RevoScope isn't open on the PC. Tests need it open or in the tray."
            "op" -> "RevoScope on the PC is too old to run tests from the phone. Update it first."
            else -> "The PC didn't accept that."
        })
        draw()
        s?.optString("said")?.takeIf { it != "" && !a.isFinishing }?.let { AlertDialog.Builder(a).setTitle("The test didn't start").setMessage(it).setPositiveButton("OK", null).show() }
    }

    private fun draw() { val run = state?.optString("run") ?: ""; cards.forEach { it.show(run) } }

    private fun send(what: String, test: String = "", secs: Int = 0) {
        if (!online) return
        waiting = true; draw()
        order(JSONObject().put("op", "test").put("do", what).put("test", test).put("secs", secs))
    }

    private fun tapped(c: TestCard) {
        if (state?.optString("run") == c.id) { send("stop"); return }
        if (c.id != "stability") { send("start", c.id); return }
        val secs = intArrayOf(60, 360, 1200)
        val cores = state?.optInt("cores") ?: 0
        fun time(s: Int): String { val m = s / 60 * cores; return if (m < 90) "$m minutes" else Reading.f(1, m / 60.0).removeSuffix(".0") + " hours" }
        AlertDialog.Builder(a).setTitle("How long?")
            .setItems(arrayOf("Quick: 1 minute per core, ${time(60)}", "Normal: 6 minutes per core, ${time(360)}", "Long: 20 minutes per core, ${time(1200)}")) { _, i ->
                AlertDialog.Builder(a).setTitle("Save your work on the PC first")
                    .setMessage("This takes about ${time(secs[i])}. If a core isn't stable, the PC can freeze or restart. RevoScope remembers which core it was.\n\nThe test runs on the PC, so it goes on if you close this app. You can stop it from either one.")
                    .setPositiveButton("Start Test") { _, _ -> send("start", "stability", secs[i]) }.setNegativeButton("Cancel", null).show()
            }.setNegativeButton("Cancel", null).show()
    }
}
