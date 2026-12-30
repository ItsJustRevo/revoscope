package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.content.res.ColorStateList
import android.os.SystemClock
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import org.json.JSONArray
import org.json.JSONObject

/** The PC's sound: which device plays and which one listens, their volume, and the volume of each program.
 *  Needs Allow Changes on the PC, but no fingerprint, so a volume can be turned in the middle of a game. */
class SoundPage(a: MainActivity) : Page(a, "Sound") {
    /** A volume: its name, a slider and a mute button. */
    private inner class Volume(private val name: String, private val key: String, private val fill: (JSONObject) -> JSONObject, private val vol: String, private val mute: String) {
        private var on = false; private var held = 0L; private var drag = false
        private val num = a.label(15f, TEXT, true).apply { fontFeatureSettings = "tnum"; gravity = Gravity.END }
        private val quiet = a.label(14f, TEXT, true).apply { gravity = Gravity.CENTER; setOnClickListener { on = !on; held = SystemClock.elapsedRealtime(); paint(); send("$key mute", fill(sound(mute)).put("value", if (on) 1 else 0)) } }
        private val bar = SeekBar(a).apply {
            max = 100; progressTintList = ColorStateList.valueOf(ACCENT); thumbTintList = ColorStateList.valueOf(ACCENT); contentDescription = "$name volume"; minimumHeight = a.dp(48)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(s: SeekBar, v: Int, me: Boolean) { num.text = "$v %"; if (me) { held = SystemClock.elapsedRealtime(); send("$key volume", fill(sound(vol)).put("value", v)) } }
                override fun onStartTrackingTouch(s: SeekBar) { drag = true; s.parent?.requestDisallowInterceptTouchEvent(true) }
                override fun onStopTrackingTouch(s: SeekBar) { drag = false; held = SystemClock.elapsedRealtime() }
            })
        }
        val view = a.row().apply { gravity = Gravity.CENTER_VERTICAL; addView(bar, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)); addView(num, LinearLayout.LayoutParams(a.dp(52), WRAP_CONTENT)); addView(quiet, LinearLayout.LayoutParams(a.dp(76), a.dp(44)).apply { marginStart = a.dp(10) }) }
        private fun paint() { quiet.text = if (on) "Muted" else "Mute"; quiet.contentDescription = "$name, " + quiet.text; quiet.setTextColor(if (on) 0xFF1B1206.toInt() else TEXT); a.press(quiet, a.box(if (on) HOT else 0xFF2A2440.toInt(), 12)); bar.alpha = if (on) 0.45f else 1f }
        fun show(v: Int, m: Boolean) {
            quiet.isEnabled = may; bar.isEnabled = may; view.alpha = if (may) 1f else 0.6f
            if (drag || SystemClock.elapsedRealtime() - held < 1500) return   // what the finger just did counts more than an older answer
            if (bar.progress != v) bar.progress = v; num.text = "$v %"; if (m != on || quiet.text == "") { on = m; paint() }
        }
    }
    /** Output or microphone. */
    private inner class Side(val key: String, title: String) {
        private var list = listOf<Pair<String, String>>(); private var main = ""; private var calls = ""
        private val one = choice("Device") { pick("Device", main, "device") }; private val two = choice("For calls") { pick("For calls", calls, "calls") }
        private val volume = Volume(title, key, { it.put("side", key) }, "volume", "mute")
        val view = card(title).apply { addView(one.first); addView(two.first); addView(volume.view, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = a.dp(6) }) }
        private fun choice(t: String, go: () -> Unit): Pair<View, TextView> {
            val v = a.label(15f, ACCENT, true).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END; gravity = Gravity.END }
            return a.row().apply { gravity = Gravity.CENTER_VERTICAL; minimumHeight = a.dp(48); a.press(this, a.box(0, 8)); setOnClickListener { go() }; addView(a.label(15f, MUTED).apply { text = t }); addView(v, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = a.dp(16) }) } to v
        }
        private fun pick(t: String, now: String, what: String) {
            if (!may || list.size < 2) return
            AlertDialog.Builder(a).setTitle(t).setSingleChoiceItems(list.map { it.second }.toTypedArray(), list.indexOfFirst { it.first == now }) { d, i -> d.dismiss(); send("$key $what", sound(what).put("side", key).put("id", list[i].first)) }.setNegativeButton("Cancel", null).show()
        }
        fun show(d: JSONObject) {
            val l = d.getJSONArray("devices"); list = List(l.length()) { l.getJSONArray(it).let { x -> x.getString(0) to x.getString(1) } }; main = d.optString("main"); calls = d.optString("calls")
            fun name(id: String) = list.firstOrNull { it.first == id }?.second ?: "None"
            one.second.text = name(main); two.second.text = name(calls); volume.view.visibility = if (list.isEmpty()) View.GONE else View.VISIBLE; volume.show(d.optInt("volume"), d.optBoolean("mute"))
        }
    }

    private var may = true
    private fun sound(what: String) = JSONObject().put("op", "sound").put("do", what)
    private fun card(t: String) = a.column().apply { background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(12)); addView(a.label(17f, TEXT, true).apply { text = t }) }
    private val out = Side("out", "Output"); private val mic = Side("in", "Microphone")
    private val hsTitle = a.label(17f, TEXT, true).apply { text = "Headset" }
    private val hsSub = a.label(13f, MUTED).apply { visibility = View.GONE; setPadding(0, a.dp(2), 0, a.dp(4)) }
    private val hsSideNum = a.label(15f, TEXT, true).apply { fontFeatureSettings = "tnum"; gravity = Gravity.END }
    private var hsDrag = false; private var hsHeld = 0L; private var hsOnline = false
    private var hsIdleChoices = listOf<Int>(); private var hsIdleNow = -1
    private var hsEqNames = listOf<String>(); private var hsEqNow = -1
    private var hsNoiseNow = -1
    private val noiseNames = arrayOf("Off", "Low", "High")
    private fun idleText(m: Int) = when { m <= 0 -> "Off"; m < 60 -> "$m min"; m == 60 -> "1 hr"; m % 60 == 0 -> "${m / 60} hrs"; else -> "${m / 60.0} hrs" }
    private fun hsChoice(t: String, go: () -> Unit): Pair<View, TextView> {
        val v = a.label(15f, ACCENT, true).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END; gravity = Gravity.END }
        return a.row().apply { gravity = Gravity.CENTER_VERTICAL; minimumHeight = a.dp(48); a.press(this, a.box(0, 8)); setOnClickListener { go() }; addView(a.label(15f, MUTED).apply { text = t }); addView(v, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = a.dp(16) }) } to v
    }
    private val hsSideBar = SeekBar(a).apply {
        max = 100; progressTintList = ColorStateList.valueOf(ACCENT); thumbTintList = ColorStateList.valueOf(ACCENT); contentDescription = "Headset sidetone"; minimumHeight = a.dp(48)
        setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(s: SeekBar, v: Int, me: Boolean) { hsSideNum.text = if (v == 0) "Off" else "$v %" }
            override fun onStartTrackingTouch(s: SeekBar) { hsDrag = true; s.parent?.requestDisallowInterceptTouchEvent(true) }
            override fun onStopTrackingTouch(s: SeekBar) {
                hsDrag = false
                if (!may || !hsOnline) return
                hsHeld = SystemClock.elapsedRealtime()
                send("hs side", sound("headset-sidetone").put("value", s.progress))
            }
        })
    }
    private val hsSideRow = a.row().apply { gravity = Gravity.CENTER_VERTICAL; addView(a.label(15f, MUTED).apply { text = "Sidetone" }); addView(hsSideBar, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = a.dp(8) }); addView(hsSideNum, LinearLayout.LayoutParams(a.dp(52), WRAP_CONTENT)) }
    private val hsIdleRow = hsChoice("Auto-shutoff") {
        if (!may || !hsOnline || hsIdleChoices.isEmpty()) return@hsChoice
        AlertDialog.Builder(a).setTitle("Auto-shutoff").setSingleChoiceItems(hsIdleChoices.map { idleText(it) }.toTypedArray(), hsIdleChoices.indexOf(hsIdleNow)) { d, i ->
            d.dismiss(); hsHeld = SystemClock.elapsedRealtime(); send("hs idle", sound("headset-inactive").put("value", hsIdleChoices[i]))
        }.setNegativeButton("Cancel", null).show()
    }
    private val hsEqRow = hsChoice("EQ Preset") {
        if (!may || !hsOnline || hsEqNames.isEmpty()) return@hsChoice
        AlertDialog.Builder(a).setTitle("EQ Preset").setSingleChoiceItems(hsEqNames.toTypedArray(), hsEqNow) { d, i ->
            d.dismiss(); hsHeld = SystemClock.elapsedRealtime(); send("hs eq", sound("headset-eq").put("value", i))
        }.setNegativeButton("Cancel", null).show()
    }
    private val hsNoiseRow = hsChoice("Mic Noise Filter") {
        if (!may || !hsOnline) return@hsChoice
        AlertDialog.Builder(a).setTitle("Mic Noise Filter").setSingleChoiceItems(noiseNames, hsNoiseNow) { d, i ->
            d.dismiss(); hsHeld = SystemClock.elapsedRealtime(); send("hs noise", sound("headset-noise").put("value", i))
        }.setNegativeButton("Cancel", null).show()
    }
    private val hsCard = a.column().apply {
        visibility = View.GONE; background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(12))
        addView(hsTitle); addView(hsSub); addView(hsSideRow); addView(hsIdleRow.first); addView(hsEqRow.first); addView(hsNoiseRow.first)
    }
    private val micHwTitle = a.label(17f, TEXT, true).apply { text = "USB Microphone" }
    private val micGainNum = a.label(15f, TEXT, true).apply { fontFeatureSettings = "tnum"; gravity = Gravity.END }
    private var micLedNames = listOf<String>(); private var micLedNow = -1
    private var micMuted = false; private var micHpfNow = -1; private var micGainDrag = false; private var micGainHeld = 0L
    private val hpfNames = arrayOf("Off", "75 Hz", "150 Hz")
    private val micLedRow = hsChoice("LED color") {
        if (!may || micLedNames.isEmpty()) return@hsChoice
        AlertDialog.Builder(a).setTitle("LED color").setSingleChoiceItems(micLedNames.toTypedArray(), micLedNow) { d, i ->
            d.dismiss(); send("mic led", sound("mic-led").put("value", i))
        }.setNegativeButton("Cancel", null).show()
    }
    private val micGainBar = SeekBar(a).apply {
        max = 36; progressTintList = ColorStateList.valueOf(ACCENT); thumbTintList = ColorStateList.valueOf(ACCENT); contentDescription = "Microphone hardware gain"; minimumHeight = a.dp(48)
        setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(s: SeekBar, v: Int, me: Boolean) { micGainNum.text = "$v dB" }
            override fun onStartTrackingTouch(s: SeekBar) { micGainDrag = true; s.parent?.requestDisallowInterceptTouchEvent(true) }
            override fun onStopTrackingTouch(s: SeekBar) { micGainDrag = false; if (!may) return; micGainHeld = SystemClock.elapsedRealtime(); send("mic gain", sound("mic-gain").put("value", s.progress)) }
        })
    }
    private val micGainRow = a.row().apply { gravity = Gravity.CENTER_VERTICAL; addView(a.label(15f, MUTED).apply { text = "HW gain" }); addView(micGainBar, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f).apply { marginStart = a.dp(8) }); addView(micGainNum, LinearLayout.LayoutParams(a.dp(56), WRAP_CONTENT)) }
    private val micHwMuteRow = hsChoice("HW mute") { if (!may) return@hsChoice; micMuted = !micMuted; send("mic mute", sound("mic-mute").put("value", if (micMuted) 1 else 0)) }
    private val micHpfRow = hsChoice("High-pass") {
        if (!may) return@hsChoice
        AlertDialog.Builder(a).setTitle("High-pass filter").setSingleChoiceItems(hpfNames, micHpfNow) { d, i ->
            d.dismiss(); send("mic hpf", sound("mic-hpf").put("value", i))
        }.setNegativeButton("Cancel", null).show()
    }
    private val micHwCard = a.column().apply {
        visibility = View.GONE; background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(12))
        addView(micHwTitle); addView(micLedRow.first); addView(micGainRow); addView(micHwMuteRow.first); addView(micHpfRow.first)
    }
    private val programs = card("Programs"); private val none = a.label(14f, MUTED).apply { text = "No program has used this output yet."; setPadding(0, a.dp(8), 0, 0) }
    private var names = listOf("?"); private var rows = listOf<Volume>()
    override val view: View = a.column().apply {
        addView(banner)
        addView(ScrollView(a).apply {
            addView(a.column().apply { setPadding(a.dp(16), 0, a.dp(16), a.dp(24)); for (v in listOf(out.view, mic.view, hsCard, micHwCard, programs)) addView(v, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = a.dp(12) }) })
        }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
    }
    init { ask = sound("state") }

    // a slider makes many requests. One is on its way at a time, and only the newest of each kind waits
    private val waiting = LinkedHashMap<String, JSONObject>(); private var sent = 0L
    private fun send(key: String, q: JSONObject) { waiting[key] = q; pump() }
    private fun pump() { val now = SystemClock.elapsedRealtime(); if (sent != 0L && now - sent < 3000) return; val k = waiting.keys.firstOrNull() ?: return; val q = waiting.remove(k)!!; sent = now; a.order(q) }
    override fun after(q: JSONObject, o: JSONObject?) { if (q.optString("do") != "state") sent = 0L; pump() }

    override fun show(o: JSONObject) {
        may = o.optBoolean("changes"); val d = o.getJSONObject("data")
        say(if (!may) "You can look, but not change anything yet. On the PC, open Phone Access in RevoScope, pick this phone and click Allow Changes." else d.optString("said"))
        d.optJSONObject("out")?.let { out.show(it) }; d.optJSONObject("in")?.let { mic.show(it) }
        val hs = d.optJSONObject("headset")
        if (hs == null) hsCard.visibility = View.GONE else {
            hsCard.visibility = View.VISIBLE
            hsTitle.text = hs.optString("name", "Headset")
            hsOnline = hs.optBoolean("online", false)
            val cm = hs.optInt("chatMix", -1)
            hsSub.text = when {
                !hsOnline -> "Headset is off or asleep."
                hs.optBoolean("canChatMix") && cm >= 0 -> if (cm == 50) "ChatMix: 50 / 50" else "ChatMix: Game ${if (cm >= 50) 100 else cm * 2}% / Chat ${if (cm <= 50) 100 else (100 - cm) * 2}%"
                else -> ""
            }
            hsSub.visibility = if (hsSub.text.isEmpty()) View.GONE else View.VISIBLE
            val ok = may && hsOnline
            hsSideRow.visibility = if (hs.optBoolean("canSidetone")) View.VISIBLE else View.GONE
            hsSideBar.isEnabled = ok; hsSideRow.alpha = if (ok) 1f else 0.55f
            if (!hsDrag && SystemClock.elapsedRealtime() - hsHeld > 2000) {
                val st = hs.optInt("sidetone", -1)
                if (st >= 0) { if (hsSideBar.progress != st) hsSideBar.progress = st; hsSideNum.text = if (st == 0) "Off" else "$st %" } else hsSideNum.text = "-"
            }
            val ic = hs.optJSONArray("inactiveChoices") ?: JSONArray()
            hsIdleChoices = List(ic.length()) { ic.getInt(it) }
            hsIdleRow.first.visibility = if (hs.optBoolean("canInactive") && hsIdleChoices.isNotEmpty()) View.VISIBLE else View.GONE
            hsIdleRow.first.isEnabled = ok; hsIdleRow.first.alpha = if (ok) 1f else 0.55f
            hsIdleNow = hs.optInt("inactive", -1)
            hsIdleRow.second.text = if (hsIdleNow >= 0) idleText(hsIdleNow) else "-"
            val eqs = hs.optJSONArray("eqNames") ?: JSONArray()
            hsEqNames = List(eqs.length()) { eqs.getString(it) }
            hsEqRow.first.visibility = if (hs.optBoolean("canEq") && hsEqNames.isNotEmpty()) View.VISIBLE else View.GONE
            hsEqRow.first.isEnabled = ok; hsEqRow.first.alpha = if (ok) 1f else 0.55f
            hsEqNow = hs.optInt("eq", -1)
            hsEqRow.second.text = if (hsEqNow in hsEqNames.indices) hsEqNames[hsEqNow] else "-"
            hsNoiseRow.first.visibility = if (hs.optBoolean("canNoise")) View.VISIBLE else View.GONE
            hsNoiseRow.first.isEnabled = ok; hsNoiseRow.first.alpha = if (ok) 1f else 0.55f
            hsNoiseNow = hs.optInt("noise", -1)
            hsNoiseRow.second.text = if (hsNoiseNow in noiseNames.indices) noiseNames[hsNoiseNow] else "-"
        }
        val mh = d.optJSONObject("micHw")
        if (mh == null) micHwCard.visibility = View.GONE else {
            micHwCard.visibility = View.VISIBLE
            micHwTitle.text = mh.optString("name", "USB Microphone")
            val ln = mh.optJSONArray("ledNames") ?: JSONArray()
            micLedNames = List(ln.length()) { ln.getString(it) }
            micLedNow = mh.optInt("led", -1)
            micLedRow.first.visibility = if (mh.optBoolean("canLed") && micLedNames.isNotEmpty()) View.VISIBLE else View.GONE
            micLedRow.first.isEnabled = may; micLedRow.first.alpha = if (may) 1f else 0.55f
            micLedRow.second.text = if (micLedNow in micLedNames.indices) micLedNames[micLedNow] else "-"
            val canGain = mh.optBoolean("canGain")
            micGainRow.visibility = if (canGain) View.VISIBLE else View.GONE
            micGainBar.isEnabled = may; micGainRow.alpha = if (may) 1f else 0.55f
            if (canGain && !micGainDrag && SystemClock.elapsedRealtime() - micGainHeld > 2000) {
                micGainBar.max = mh.optInt("maxGain", 36)
                val g = mh.optInt("gain", -1)
                if (g >= 0) { if (micGainBar.progress != g) micGainBar.progress = g; micGainNum.text = "$g dB" } else micGainNum.text = "-"
            }
            val canMute = mh.optBoolean("canMute"); micMuted = mh.optBoolean("muted")
            micHwMuteRow.first.visibility = if (canMute) View.VISIBLE else View.GONE
            micHwMuteRow.first.isEnabled = may; micHwMuteRow.first.alpha = if (may) 1f else 0.55f
            micHwMuteRow.second.text = if (micMuted) "Muted" else "On"
            val canHpf = mh.optBoolean("canHpf"); micHpfNow = mh.optInt("hpf", -1)
            micHpfRow.first.visibility = if (canHpf) View.VISIBLE else View.GONE
            micHpfRow.first.isEnabled = may; micHpfRow.first.alpha = if (may) 1f else 0.55f
            micHpfRow.second.text = if (micHpfNow in hpfNames.indices) hpfNames[micHpfNow] else "-"
        }
        val l = d.optJSONArray("programs") ?: JSONArray(); val now = List(l.length()) { l.getJSONArray(it).getString(0) }
        if (now != names) {
            names = now; while (programs.childCount > 1) programs.removeViewAt(1); if (now.isEmpty()) programs.addView(none)
            rows = now.map { n -> programs.addView(a.label(15f, TEXT).apply { text = n; maxLines = 1; ellipsize = TextUtils.TruncateAt.END; setPadding(0, a.dp(12), 0, 0) }); Volume(n, n, { it.put("id", n) }, "program-volume", "program-mute").also { programs.addView(it.view) } }
        }
        rows.forEachIndexed { i, r -> l.getJSONArray(i).let { r.show(it.getInt(1), it.getBoolean(2)) } }
    }
}
