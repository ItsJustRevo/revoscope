package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.content.Context
import android.content.res.ColorStateList
import android.graphics.Color
import android.text.Editable
import android.text.TextUtils
import android.text.TextWatcher
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.InputMethodManager
import android.widget.BaseAdapter
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView
import org.json.JSONObject

/** A box to type in, the same on every page. */
fun MainActivity.searchBox(words: String, changed: (String) -> Unit) = EditText(this).apply {
    hint = words; setTextColor(TEXT); setHintTextColor(MUTED); textSize = 16f; background = box(PANEL, 12, LINE); setPadding(dp(16), 0, dp(16), 0); isSingleLine = true
    addTextChangedListener(object : TextWatcher { override fun afterTextChanged(e: Editable?) = changed(e.toString()); override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}; override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {} })
}
fun words(t: String) = t.trim().lowercase().split(' ').filter { it != "" }

/** A page with a button that starts something on the PC. It follows the same state as the Tests tab. */
abstract class ActionPage(a: MainActivity, title: String, about: String) : Page(a, title) {
    protected val button = a.label(17f, TEXT, true).apply { gravity = Gravity.CENTER; setOnClickListener { tapped() } }
    protected val note = a.label(15f, ACCENT).apply { setPadding(0, a.dp(12), 0, 0); visibility = View.GONE }
    protected val body = a.column()
    protected var state: JSONObject? = null
    private var sent = 0L
    override val view: View = a.column().apply {
        addView(banner)
        addView(ScrollView(a).apply {
            addView(a.column().apply {
                setPadding(a.dp(20), 0, a.dp(20), a.dp(24)); addView(a.label(15f, MUTED).apply { text = about })
                addView(button, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(56)).apply { topMargin = a.dp(16) }); addView(note); addView(body, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            })
        }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
    }
    init { ask = JSONObject().put("op", "test").put("do", "state"); paint("...", false, false) }

    abstract fun tapped()
    abstract fun draw(d: JSONObject)
    override fun show(o: JSONObject) { sent = 0; val d = o.getJSONObject("data"); state = d; draw(d) }
    protected fun send(what: String, test: String) {
        if (System.nanoTime() - sent < 10_000_000_000L) return   // one tap, one request
        sent = System.nanoTime(); a.order(JSONObject().put("op", "test").put("do", what).put("test", test))
    }
    protected fun paint(t: String, on: Boolean, busy: Boolean) {
        if (button.text.toString() != t) button.text = t
        a.press(button, a.box(if (busy) DIM else if (on) ACCENT else PANEL, 12, if (busy) ACCENT else LINE)); button.isClickable = on; button.isEnabled = on
        button.setTextColor(if (busy) TEXT else if (on) 0xFF1B1206.toInt() else MUTED)
    }
    protected fun TextView.say(t: String) { if (text.toString() != t) text = t; visibility = if (t == "") View.GONE else View.VISIBLE }
}

class SpeedPage(a: MainActivity) : ActionPage(a, "Speed Test", "Tests the PC's internet connection, not the phone's. It takes about 20 seconds and can use a few GB on a fast line.") {
    private val now = a.label(44f, TEXT, true).apply { fontFeatureSettings = "tnum"; gravity = Gravity.CENTER; setPadding(0, a.dp(20), 0, 0); visibility = View.GONE }
    private val bar = ProgressBar(a, null, android.R.attr.progressBarStyleHorizontal).apply { isIndeterminate = true; indeterminateTintList = ColorStateList.valueOf(ACCENT); visibility = View.GONE }
    private val list = a.column(); private var shown = ""
    init { body.addView(now, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT)); body.addView(bar, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT)); body.addView(list) }
    private fun mbps(v: Double) = if (v.isNaN()) "-" else if (v >= 1000) Reading.f(2, v / 1000) + " Gbps" else Reading.f(if (v < 10) 1 else 0, v) + " Mbps"
    private fun ms(v: Double) = if (v.isNaN()) "-" else Reading.f(if (v < 10) 1 else 0, v) + " ms"

    override fun tapped() = if (state?.optString("run") == "speed") send("stop", "speed") else send("start", "speed")
    override fun draw(d: JSONObject) {
        val run = d.optString("run"); val me = run == "speed"; val s = d.optJSONObject("speed")
        if (s == null) { say("RevoScope on the PC is too old for this page. Update it first."); return }
        paint(if (me) "Stop" else "Start Speed Test", me || run == "", me)
        note.say(if (me) d.optString("note") else if (run != "") "Another test is running on the PC." else s.optString("error"))
        val v = s.optDouble("live", 0.0); now.say(if (me && v > 0) mbps(v) else ""); bar.visibility = if (me) View.VISIBLE else View.GONE
        val l = s.getJSONArray("past"); if (l.toString() == shown) return
        shown = l.toString(); list.removeAllViews()
        for (i in 0 until l.length()) l.getJSONObject(i).let { r ->
            val c = a.column().apply { background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(14)) }
            fun n(k: String) = r.optDouble(k)
            c.addView(a.label(13f, MUTED).apply { text = (if (i == 0) "Latest, " else "") + r.optString("when") })
            c.addView(a.row().apply {
                setPadding(0, a.dp(6), 0, 0)
                for ((t, x) in listOf("Download" to mbps(n("down")), "Upload" to mbps(n("up")), "Ping" to ms(n("ping")))) addView(a.column().apply { addView(a.label(13f, MUTED).apply { text = t }); addView(a.label(if (i == 0) 19f else 16f, TEXT, true).apply { text = x; fontFeatureSettings = "tnum"; maxLines = 1 }) }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            })
            if (i == 0) c.addView(a.label(14f, MUTED).apply { text = "While the line is busy, the ping goes up by ${ms(n("added"))} (grade ${r.optString("grade")}).\nServer: ${r.optString("server")}. Used ${Reading.f(1, n("mb") / 1000)} GB."; setPadding(0, a.dp(8), 0, 0) })
            list.addView(c, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = a.dp(if (i == 0) 20 else 10) })
        }
    }
}

class CapturePage(a: MainActivity) : ActionPage(a, "Capture", "Records FPS and stutters for a part of your game, for example one match. RevoScope saves a report for each capture.") {
    private val time = a.label(44f, TEXT, true).apply { fontFeatureSettings = "tnum"; gravity = Gravity.CENTER; setPadding(0, a.dp(20), 0, 0) }
    private val hint = a.label(15f, MUTED).apply { setPadding(0, a.dp(16), 0, 0) }
    private val allowNote = a.label(13f, MUTED).apply { text = "Turn on Allow Changes for this phone on the PC to change these."; setPadding(0, a.dp(4), 0, a.dp(6)); visibility = View.GONE }
    private var may = true
    private var autoOn = true
    private var minMins = 2
    private var keepCount = 0
    private var notifyOn = true

    private fun choiceRow(label: String, onTap: () -> Unit): Pair<LinearLayout, TextView> {
        val v = a.label(15f, ACCENT, true).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END; gravity = Gravity.END }
        val r = a.row().apply {
            gravity = Gravity.CENTER_VERTICAL; minimumHeight = a.dp(48); a.press(this, a.box(0, 8))
            setOnClickListener { onTap() }
            addView(a.label(15f, MUTED).apply { text = label })
            addView(v, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = a.dp(16) })
        }
        return r to v
    }

    private val autoRow = choiceRow("Auto-Save Full Game Sessions") { if (may) sendSession("auto", if (autoOn) 0 else 1) }
    private val minRow = choiceRow("Save After") {
        if (!may || !autoOn) return@choiceRow
        val vals = intArrayOf(1, 2, 5, 10)
        val labels = arrayOf("1 Minute", "2 Minutes", "5 Minutes", "10 Minutes")
        val picked = vals.indexOf(minMins).coerceAtLeast(0)
        AlertDialog.Builder(a).setTitle("Save a Full Session After").setSingleChoiceItems(labels, picked) { d, i ->
            d.dismiss()
            if (vals[i] != minMins) sendSession("min", vals[i])
        }.setNegativeButton("Cancel", null).show()
    }
    private val keepRow = choiceRow("Keep Reports") {
        if (!may || !autoOn) return@choiceRow
        val vals = intArrayOf(0, 10, 25, 50)
        val labels = arrayOf("Keep All", "Last 10", "Last 25", "Last 50")
        val picked = vals.indexOf(keepCount).coerceAtLeast(0)
        AlertDialog.Builder(a).setTitle("Keep Full Game Sessions").setSingleChoiceItems(labels, picked) { d, i ->
            d.dismiss()
            if (vals[i] != keepCount) sendSession("keep", vals[i])
        }.setNegativeButton("Cancel", null).show()
    }
    private val notifyRow = choiceRow("Saved Notification") { if (may && autoOn) sendSession("notify", if (notifyOn) 0 else 1) }

    private val sessionCard = a.column().apply {
        background = a.box(PANEL, 16, LINE)
        setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(10))
        addView(a.label(17f, TEXT, true).apply { text = "Full Game Sessions" })
        addView(allowNote)
        addView(autoRow.first)
        addView(minRow.first)
        addView(keepRow.first)
        addView(notifyRow.first)
        visibility = View.GONE
    }

    private val reportsButton = a.label(16f, TEXT, true).apply {
        text = "View Game Reports"
        gravity = Gravity.CENTER
        a.press(this, a.box(PANEL, 12, LINE))
        setOnClickListener { a.open(ListPage(a, "Game Reports", "reports", listOf("All" to 0, "Sessions" to 1, "Captures" to 2))) }
    }

    init {
        body.addView(time, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        body.addView(hint)
        body.addView(sessionCard, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = a.dp(18) })
        body.addView(reportsButton, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(50)).apply { topMargin = a.dp(12) })
        time.visibility = View.GONE
    }

    private fun sendSession(key: String, value: Int) {
        a.order(JSONObject().put("op", "test").put("do", "session").put("key", key).put("value", value))
    }

    override fun show(o: JSONObject) {
        may = o.optBoolean("changes", true)
        super.show(o)
    }

    /** The button and what it says, for the top of the Reports tab. */
    fun header(): List<View> = listOf(banner, button, time, note).onEach { (it.parent as? android.view.ViewGroup)?.removeView(it) }

    override fun tapped() = send(if (state?.optJSONObject("capture")?.optBoolean("on") == true) "stop" else "start", "capture")

    override fun draw(d: JSONObject) {
        val c = d.optJSONObject("capture"); if (c == null) { say("RevoScope on the PC is too old for this page. Update it first."); return }
        val on = c.optBoolean("on"); val can = c.optBoolean("can"); val game = d.optString("game"); val s = c.optInt("secs")
        paint(if (on) "Stop Capture" else "Start Capture", on || can, on)
        note.say(if (on) "Capturing $game" else if (can) "Ready: $game" else if (game != "") "$game is running, but its frames aren't being measured yet." else "Start a game on the PC first.")
        time.say(if (on) "${s / 60}:${(s % 60).toString().padStart(2, '0')}" else "")
        hint.text = "When you stop, the report appears under Reports, after a few seconds."

        if (!c.has("auto")) { sessionCard.visibility = View.GONE; return }
        sessionCard.visibility = View.VISIBLE
        autoOn = c.optBoolean("auto", true)
        minMins = c.optInt("min", 2)
        keepCount = c.optInt("keep", 0)
        notifyOn = c.optBoolean("notify", true)

        allowNote.visibility = if (may) View.GONE else View.VISIBLE
        autoRow.second.text = if (autoOn) "On" else "Off"
        minRow.second.text = if (minMins == 1) "1 Minute" else "$minMins Minutes"
        keepRow.second.text = if (keepCount == 0) "Keep All" else "Last $keepCount"
        notifyRow.second.text = if (notifyOn) "On" else "Off"

        autoRow.first.isEnabled = may; autoRow.first.alpha = if (may) 1f else 0.55f
        val subOn = may && autoOn
        for (row in listOf(minRow.first, keepRow.first, notifyRow.first)) {
            row.isEnabled = subOn
            row.alpha = if (subOn) 1f else 0.5f
        }
    }
}

/** Finds pages, tests and readings by name. */
class SearchPage(a: MainActivity, private val entries: List<Entry>, private val reading: (Reading, String) -> Unit) : Page(a, "Search") {
    private class Hit(val name: String, val sub: String, val value: String, val go: () -> Unit)
    private var snap: Snap? = null; private var hits = listOf<Hit>()
    private val none = a.label(15f, MUTED).apply { setPadding(a.dp(20), a.dp(12), a.dp(20), 0) }
    private val find = a.searchBox("Page, test or reading") { sift() }
    private val adapter = object : BaseAdapter() {
        override fun getCount() = hits.size
        override fun getItem(i: Int) = hits[i]
        override fun getItemId(i: Int) = i.toLong()
        override fun getView(i: Int, old: View?, parent: ViewGroup): View {
            val v = (old as? LinearLayout) ?: a.row().apply {
                gravity = Gravity.CENTER_VERTICAL; setPadding(a.dp(20), a.dp(10), a.dp(20), a.dp(10)); minimumHeight = a.dp(56)
                addView(a.column().apply { addView(a.label(16f, TEXT)); addView(a.label(13f, MUTED).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }) }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                addView(a.label(16f, TEXT, true).apply { fontFeatureSettings = "tnum" }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = a.dp(12) })
            }
            val h = hits[i]; val c = v.getChildAt(0) as LinearLayout
            (c.getChildAt(0) as TextView).text = h.name; (c.getChildAt(1) as TextView).text = h.sub; (v.getChildAt(1) as TextView).apply { text = h.value; visibility = if (h.value == "") View.GONE else View.VISIBLE }
            return v
        }
    }
    override val view: View = a.column().apply {
        addView(find, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(52)).apply { setMargins(a.dp(16), 0, a.dp(16), a.dp(4)) }); addView(none)
        addView(ListView(a).apply { divider = null; adapter = this@SearchPage.adapter; setOnItemClickListener { _, _, i, _ -> keys(false); hits[i].go() } }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
    }
    init { banner.visibility = View.GONE; sift(); find.post { find.requestFocus(); keys(true) } }
    private fun keys(on: Boolean) { val m = a.getSystemService(Context.INPUT_METHOD_SERVICE) as InputMethodManager; if (on) m.showSoftInput(find, 0) else m.hideSoftInputFromWindow(find.windowToken, 0) }
    override fun closed() = keys(false)

    override fun show(o: JSONObject) {}
    override fun snap(s: Snap) { snap = s; sift() }
    private fun extra(h: Hw) = when { h.type == "Cpu" -> "cpu processor"; h.type.startsWith("Gpu") -> "gpu graphics card"; h.type == "Memory" -> "memory ram"; h.type == "Storage" -> "drive disk ssd"; h.type == "Network" -> "network"; h.type == "Battery" -> "wireless battery charge mouse headset keyboard controller gamepad"; else -> "motherboard" }
    private fun sift() {
        val w = words(find.text.toString()); val l = mutableListOf<Hit>()
        entries.filter { e -> val t = (e.name + " " + e.about + " " + e.words + " " + e.group).lowercase(); w.all { t.contains(it) } }.sortedBy { e -> if (w.all { e.name.lowercase().contains(it) }) 0 else 1 }.forEach { e -> l += Hit(e.name, e.about, "", e.go) }
        if (w.isNotEmpty()) snap?.hardware?.forEach { h -> val x = (h.name + " " + extra(h)).lowercase(); h.readings.forEach { r -> if (l.size < 100 && r.value != null) { val t = x + " " + r.label.lowercase() + " " + r.type.lowercase(); if (w.all { t.contains(it) }) l += Hit(r.label, h.name, r.text()) { reading(r, h.name) } } } }
        hits = l; none.text = if (l.isEmpty()) "Nothing matches. Try a shorter word." else if (w.isEmpty()) "Try \"gpu temp\", \"fan\" or \"drivers\"." else ""; none.visibility = if (none.text == "") View.GONE else View.VISIBLE
        adapter.notifyDataSetChanged()
    }
}

/** Something you can open, from More or from the search. */
class Entry(val group: String, val name: String, val about: String, val words: String, val icon: Int = 0, val go: () -> Unit)
