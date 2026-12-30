package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.content.res.ColorStateList
import android.os.SystemClock
import android.text.InputType
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import org.json.JSONArray
import org.json.JSONObject
import kotlin.math.ln
import kotlin.math.pow
import kotlin.math.roundToInt

/** What the Display and Mouse pages share. Like Sound they need Allow Changes on the PC, but no fingerprint, so they can be used in the middle of a game. */
abstract class GearPage(a: MainActivity, title: String, private val op: String) : Page(a, title) {
    protected var may = true
    protected fun order(what: String) = JSONObject().put("op", op).put("do", what)
    protected fun card(t: String) = a.column().apply { background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(12)); addView(a.label(17f, TEXT, true).apply { text = t }) }
    protected fun page(cards: List<View>): View = a.column().apply {
        addView(banner)
        addView(ScrollView(a).apply { addView(a.column().apply { setPadding(a.dp(16), 0, a.dp(16), a.dp(24)); for (v in cards) addView(v, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = a.dp(12) }) }) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
    }
    protected fun button(t: String, go: () -> Unit) = a.label(15f, TEXT, true).apply { text = t; gravity = Gravity.CENTER; a.press(this, a.box(0xFF2A2440.toInt(), 12)); setOnClickListener { go() } }
    /** A name on the left and what it is now on the right. */
    protected fun choice(t: String, go: () -> Unit): Pair<LinearLayout, TextView> {
        val v = a.label(15f, ACCENT, true).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END; gravity = Gravity.END }
        return a.row().apply { gravity = Gravity.CENTER_VERTICAL; minimumHeight = a.dp(48); a.press(this, a.box(0, 8)); setOnClickListener { if (may) go() }; addView(a.label(15f, MUTED).apply { text = t }); addView(v, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = a.dp(16) }) } to v
    }
    /** A slider with its name and number. live sends while the finger moves, otherwise only when it lets go. */
    protected inner class Knob(name: String, most: Int, private val live: Boolean, private val word: (Int) -> String, private val go: (Int) -> Unit) {
        private var held = 0L; private var drag = false
        private val num = a.label(15f, TEXT, true).apply { fontFeatureSettings = "tnum"; gravity = Gravity.END }
        private val bar = SeekBar(a).apply {
            max = most; progressTintList = ColorStateList.valueOf(ACCENT); thumbTintList = ColorStateList.valueOf(ACCENT); contentDescription = name; minimumHeight = a.dp(48)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(s: SeekBar, v: Int, me: Boolean) { num.text = word(v); if (me) { held = SystemClock.elapsedRealtime(); if (live || !drag) go(v) } }
                override fun onStartTrackingTouch(s: SeekBar) { drag = true; s.parent?.requestDisallowInterceptTouchEvent(true) }
                override fun onStopTrackingTouch(s: SeekBar) { drag = false; held = SystemClock.elapsedRealtime(); if (!live) go(s.progress) }
            })
        }
        val view = a.column().apply {
            addView(a.row().apply { setPadding(0, a.dp(10), 0, 0); addView(a.label(15f, MUTED).apply { text = name }); addView(num, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)) }); addView(bar, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
        fun show(at: Int, said: String) {
            bar.isEnabled = may; view.alpha = if (may) 1f else 0.6f
            if (drag || SystemClock.elapsedRealtime() - held < 1500) return   // what the finger just did counts more than an older answer
            if (bar.progress != at) bar.progress = at; num.text = said
        }
    }

    // one request is on its way at a time, and only the newest of each kind waits
    private val waiting = LinkedHashMap<String, JSONObject>(); private var sent = 0L
    protected fun send(key: String, q: JSONObject) { waiting[key] = q; pump() }
    private fun pump() { val now = SystemClock.elapsedRealtime(); if (sent != 0L && now - sent < 6000) return; val k = waiting.keys.firstOrNull() ?: return; val q = waiting.remove(k)!!; sent = now; a.order(q) }
    override fun after(q: JSONObject, o: JSONObject?) { if (q.optString("do") != "state") sent = 0L; pump() }

    private var told = ""; private var toldAt = 0L
    final override fun show(o: JSONObject) {
        may = o.optBoolean("changes"); val d = o.getJSONObject("data"); val t = d.optString("said"); val now = SystemClock.elapsedRealtime()
        if (t != "") { told = t; toldAt = now } else if (now - toldAt > 6000) told = ""   // long enough to read it, although the next answer comes after two seconds
        say(if (!may) "You can look, but not change anything yet. On the PC, open Phone Access in RevoScope, pick this phone and click Allow Changes." else told)
        fill(d)
    }
    protected abstract fun fill(d: JSONObject)
    protected fun ints(l: JSONArray?) = if (l == null) listOf() else List(l.length()) { l.getInt(it) }
}

/** Brightness, contrast, HDR and refresh rate of each monitor. */
class DisplayPage(a: MainActivity) : GearPage(a, "Display", "display") {
    private var all = listOf<JSONObject>(); private var picked = ""; private var names = listOf("?")
    private val now get() = all.firstOrNull { it.optString("id") == picked }
    private fun hz(v: Int) = when (v) { 23 -> "23.976"; 29 -> "29.97"; 59 -> "59.94"; 119 -> "119.88"; else -> "$v" } + " Hz"
    private fun to(what: String, v: Int) = send("$picked $what", order(what).put("id", picked).put("value", v))
    private val keepText = a.label(15f, TEXT)
    private val keep = card("Keep this refresh rate?").apply {
        background = a.box(PANEL, 16, ACCENT); addView(keepText.apply { setPadding(0, a.dp(6), 0, a.dp(10)); accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE }); visibility = View.GONE
        addView(a.row().apply { addView(button("Go Back") { send("answer", order("back")) }, LinearLayout.LayoutParams(0, a.dp(48), 1f)); addView(button("Keep") { send("answer", order("keep")) }.apply { setTextColor(0xFF1B1206.toInt()); a.press(this, a.box(ACCENT, 12)) }, LinearLayout.LayoutParams(0, a.dp(48), 1f).apply { marginStart = a.dp(10) }) })
    }
    private val which = FrameLayout(a)
    private val light = Knob("Brightness", 100, true, { "$it %" }) { to("brightness", it) }; private val contrast = Knob("Contrast", 100, true, { "$it %" }) { to("contrast", it) }
    private val dark = a.label(14f, MUTED).apply { text = "This monitor doesn't take brightness from a PC. Some have a DDC/CI switch in their own menu."; setPadding(0, a.dp(8), 0, a.dp(4)) }
    private val rate = choice("Refresh rate") {
        val m = now ?: return@choice; val l = ints(m.optJSONArray("rates")); if (l.size < 2) return@choice
        AlertDialog.Builder(a).setTitle("Refresh rate").setSingleChoiceItems(l.map { hz(it) }.toTypedArray(), l.indexOf(m.optInt("hz"))) { d, i -> d.dismiss(); if (l[i] != m.optInt("hz")) to("hz", l[i]) }.setNegativeButton("Cancel", null).show()
    }
    private val hdr = choice("HDR") { val m = now ?: return@choice; if (m.optBoolean("hdrcan")) to("hdr", if (m.optBoolean("hdr")) 0 else 1) }
    private val levels = card("Screen").apply { addView(light.view); addView(contrast.view); addView(dark) }
    private val size = a.label(14f, MUTED).apply { setPadding(0, a.dp(2), 0, a.dp(4)) }
    private val picture = card("Picture").apply { addView(size); addView(rate.first); addView(hdr.first) }
    override val view: View = page(listOf(keep, which, levels, picture))
    init { ask = order("state") }

    override fun fill(d: JSONObject) {
        val l = d.getJSONArray("monitors"); all = List(l.length()) { l.getJSONObject(it) }; if (all.none { it.optString("id") == picked }) picked = all.firstOrNull()?.optString("id") ?: ""
        val left = d.optInt("left"); keep.visibility = if (left > 0) View.VISIBLE else View.GONE; if (left > 0) keepText.text = d.optString("waits") + " It goes back by itself in $left s."
        val n = all.map { it.optString("name") }
        if (n != names) { names = n; which.removeAllViews(); if (n.size > 1) which.addView(chips(n, all.indexOfFirst { it.optString("id") == picked }) { i -> picked = all[i].optString("id"); draw() }.apply { setPadding(0, 0, 0, 0) }); which.visibility = if (n.size > 1) View.VISIBLE else View.GONE }
        draw()
    }
    private fun draw() {
        val m = now; for (v in listOf<View>(levels, picture)) v.visibility = if (m == null) View.GONE else View.VISIBLE; if (m == null) return
        val b = m.optInt("bright", -1); val c = m.optInt("contrast", -1); light.view.visibility = if (b < 0) View.GONE else View.VISIBLE; contrast.view.visibility = if (c < 0) View.GONE else View.VISIBLE; dark.visibility = if (b < 0 && c < 0) View.VISIBLE else View.GONE
        light.show(b, "$b %"); contrast.show(c, "$c %"); size.text = names.getOrElse(all.indexOf(m)) { "" } + ", " + m.optInt("w") + " x " + m.optInt("h") + if (m.optBoolean("main") && all.size > 1) ", main monitor" else ""
        rate.second.text = hz(m.optInt("hz")); hdr.second.text = if (!m.optBoolean("hdrcan")) "Not on this monitor" else if (m.optBoolean("hdr")) "On" else "Off"; hdr.first.contentDescription = "HDR, " + hdr.second.text
    }
}

/** DPI, the steps of the DPI button and the polling rate. */
class MousePage(a: MainActivity) : GearPage(a, "Mouse", "mouse") {
    private var low = 100; private var high = 30000; private var dpi = 0; private var steps = listOf<Int>(); private var drawn = listOf(-1); private var hzNow = 0; private var rates = listOf<Int>()
    private fun at(v: Int) = (1000 * ln(v / low.toDouble()) / ln(high / low.toDouble())).roundToInt()
    private fun dpiAt(p: Int): Int { val v = low * (high / low.toDouble()).pow(p / 1000.0); val s = if (v < 3000) 50 else if (v < 10000) 100 else 500; return ((v / s).roundToInt() * s).coerceIn(low, high) }   // finer steps where people play
    private fun set(v: Int) { if (dpi > 0) send("dpi", order("dpi").put("value", v.coerceIn(low, high))) }
    private val name = a.label(14f, MUTED).apply { setPadding(0, a.dp(2), 0, 0) }
    private val knob = Knob("DPI", 1000, false, { dpiAt(it).toString() }) { set(dpiAt(it)) }
    private val fast = a.row().apply { setPadding(0, a.dp(4), 0, a.dp(4)) }
    private val edit = choice("DPI button") {
        val t = EditText(a).apply { inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS; setText(steps.joinToString(", ")); setSelection(text.length); contentDescription = "DPI steps with commas between them" }
        AlertDialog.Builder(a).setTitle("Steps of the DPI button").setMessage("Up to 5, with commas between them. They are kept in the mouse.").setView(FrameLayout(a).apply { setPadding(a.dp(20), 0, a.dp(20), 0); addView(t) }).setPositiveButton("Save") { _, _ -> send("steps", order("steps").put("id", t.text.toString().take(100))) }.setNegativeButton("Cancel", null).show()
    }
    private val rate = choice("Polling rate") { if (rates.isNotEmpty()) AlertDialog.Builder(a).setTitle("Polling rate").setSingleChoiceItems(rates.map { "$it Hz" }.toTypedArray(), rates.indexOf(hzNow)) { d, i -> d.dismiss(); send("rate", order("rate").put("value", rates[i])) }.setNegativeButton("Cancel", null).show() }
    private val main = card("Sensitivity").apply { addView(name); addView(knob.view); addView(fast) }; private val more = card("Settings in the mouse").apply { addView(edit.first); addView(rate.first) }
    private val note = a.label(14f, MUTED).apply { setPadding(a.dp(4), 0, a.dp(4), 0) }
    override val view: View = page(listOf(main, more, note))
    init { ask = order("state") }

    override fun fill(d: JSONObject) {
        val who = d.optString("name"); val awake = d.optBoolean("awake"); val canSteps = d.optBoolean("canSteps", true)
        rates = ints(d.optJSONArray("rates"))
        main.visibility = if (who == "" || !awake) View.GONE else View.VISIBLE
        edit.first.visibility = if (canSteps) View.VISIBLE else View.GONE
        rate.first.visibility = if (rates.isNotEmpty()) View.VISIBLE else View.GONE
        more.visibility = if (who != "" && awake && (canSteps || rates.isNotEmpty())) View.VISIBLE else View.GONE
        note.text = if (who == "") "No supported mouse is connected to the PC. Works with Razer, Logitech G, ASUS ROG and SteelSeries mice." else if (!awake) "$who is asleep or off. Move it to wake it up." else if (d.optBoolean("app")) "Your mouse's own app (Synapse, G HUB, Armoury Crate or SteelSeries GG) has profiles of its own and replaces these settings when it switches, such as when a game starts or closes. RevoScope on the PC can set them again, see Game Profiles there." else ""
        if (who == "" || !awake) return
        low = d.optInt("low", 100); high = d.optInt("high", 30000); dpi = d.optInt("dpi"); hzNow = d.optInt("hz"); steps = ints(d.optJSONArray("steps")); name.text = who + if (d.optBoolean("wired")) ", on its cable" else ", wireless"
        knob.show(at(dpi), dpi.toString()); edit.second.text = if (steps.isEmpty()) "Unknown" else steps.joinToString(", "); rate.second.text = if (hzNow == 0) "Unknown" else "$hzNow Hz"
        val quick = if (steps.size > 1) steps else listOf(-50, 50)   // the steps as buttons, or a bit less and a bit more
        val look = quick + dpi
        if (look != drawn) { drawn = look; fast.removeAllViews(); quick.forEachIndexed { i, v -> fast.addView(button(if (v < 0) "- 50" else if (steps.size > 1) "$v" else "+ 50") { set(if (steps.size > 1) v else dpi + v) }.apply { if (steps.size > 1 && v == dpi) a.press(this, a.box(0xFF4A3218.toInt(), 12, ACCENT)) }, LinearLayout.LayoutParams(0, a.dp(48), 1f).apply { if (i > 0) marginStart = a.dp(8) }) } }
        fast.alpha = if (may) 1f else 0.6f; for (i in 0 until fast.childCount) fast.getChildAt(i).isEnabled = may
    }
}

/** The PC's keyboard: polling rate, Fn-lock and lighting for Logitech (HID++ 2.0) and Razer keyboards. */
class KeyboardPage(a: MainActivity) : GearPage(a, "Keyboard", "keyboard") {
    private var rates = listOf<Int>(); private var hzNow = 0; private var fnOn = false; private var lightToggle = false; private var lightVal = -1
    private val name = a.label(14f, MUTED).apply { setPadding(0, a.dp(2), 0, 0) }
    private val rate = choice("Polling rate") { if (rates.isNotEmpty()) AlertDialog.Builder(a).setTitle("Polling rate").setSingleChoiceItems(rates.map { "$it Hz" }.toTypedArray(), rates.indexOf(hzNow)) { d, i -> d.dismiss(); send("rate", order("rate").put("value", rates[i])) }.setNegativeButton("Cancel", null).show() }
    private val fn = choice("Fn-key lock") { send("fn", order("fn").put("value", if (fnOn) 0 else 1)) }
    private val lightBtn = choice("Lighting") { send("light", order("light").put("value", if (lightVal > 0) 0 else 100)) }
    private val lightKnob = Knob("Brightness", 100, false, { if (it == 0) "Off" else "$it %" }) { send("light", order("light").put("value", it)) }
    private val main = card("Keyboard").apply { addView(name); addView(rate.first); addView(fn.first); addView(lightBtn.first); addView(lightKnob.view) }
    private val note = a.label(14f, MUTED).apply { setPadding(a.dp(4), 0, a.dp(4), 0) }
    override val view: View = page(listOf(main, note))
    init { ask = order("state") }

    override fun fill(d: JSONObject) {
        val who = d.optString("name"); val awake = d.optBoolean("awake")
        main.visibility = if (who == "" || !awake) View.GONE else View.VISIBLE
        note.text = if (who == "") "No supported keyboard is connected to the PC. Works with Logitech (HID++ 2.0) and Razer keyboards." else if (!awake) "$who didn't answer. Wake it up and try again." else ""
        if (who == "" || !awake) return
        name.text = who + if (d.optBoolean("wired")) ", on its cable" else ", wireless"
        rates = ints(d.optJSONArray("rates")); hzNow = d.optInt("hz")
        rate.first.visibility = if (rates.isNotEmpty()) View.VISIBLE else View.GONE
        rate.second.text = if (hzNow == 0) "Unknown" else "$hzNow Hz"
        val canFn = d.optBoolean("canFn"); fnOn = d.optBoolean("fn")
        fn.first.visibility = if (canFn) View.VISIBLE else View.GONE
        fn.second.text = if (fnOn) "On" else "Off"
        val canLight = d.optBoolean("canLight"); lightToggle = d.optBoolean("lightToggle"); lightVal = d.optInt("light", -1)
        lightBtn.first.visibility = if (canLight && lightToggle) View.VISIBLE else View.GONE
        lightBtn.second.text = if (lightVal == 0) "Off" else "On"
        lightKnob.view.visibility = if (canLight && !lightToggle) View.VISIBLE else View.GONE
        if (canLight && !lightToggle && lightVal >= 0) lightKnob.show(lightVal, if (lightVal == 0) "Off" else "$lightVal %")
    }
}
