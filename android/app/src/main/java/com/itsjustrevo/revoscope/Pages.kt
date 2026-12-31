package com.itsjustrevo.revoscope

import android.content.Context
import android.content.res.ColorStateList
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.text.TextUtils
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.BaseAdapter
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.ProgressBar
import android.widget.ScrollView
import android.widget.TextView
import org.json.JSONArray
import org.json.JSONObject

/** A page opened from More or from a reading. ask is sent to the PC every two seconds while the page is open. */
abstract class Page(protected val a: MainActivity, val title: String) {
    abstract val view: View
    var ask: JSONObject? = null
        protected set
    protected val banner = a.label(15f, MUTED).apply { setPadding(a.dp(20), a.dp(8), a.dp(20), a.dp(8)); text = "Loading..."; accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE }

    protected abstract fun show(o: JSONObject)
    open fun snap(s: Snap) {}
    open fun closed() {}
    protected open fun after(q: JSONObject, o: JSONObject?) {}

    fun got(q: JSONObject, o: JSONObject?, bad: String) {
        if (q.toString() != ask?.toString() && !(q.optString("op").let { it == "test" || it == "sound" || it == "display" || it == "mouse" } && ask?.optString("op") == q.optString("op"))) return   // an answer to an earlier choice
        say(when {
            o != null -> ""
            bad == "app" -> "RevoScope isn't open on the PC. This page needs it open or in the tray."
            bad == "op" -> "RevoScope on the PC is too old for this page. Update it first."
            bad == "off" -> "Changes from this phone are off. Turn them on in RevoScope on the PC, under Phone Access."
            else -> "The PC couldn't show this page."
        })
        if (o != null) show(o); after(q, o)
    }
    protected fun say(t: String) { if (banner.text.toString() != t) banner.text = t; banner.visibility = if (t == "") View.GONE else View.VISIBLE }

    /** A row of choices, one of them picked. */
    protected fun chips(names: List<String>, start: Int, pick: (Int) -> Unit): LinearLayout {
        val r = a.row().apply { setPadding(a.dp(16), 0, a.dp(16), a.dp(8)) }
        fun paint(on: Int) { for (i in 0 until r.childCount) (r.getChildAt(i) as TextView).apply { isSelected = i == on; a.press(this, a.box(if (i == on) DIM else PANEL, 12, if (i == on) ACCENT else LINE)) } }
        names.forEachIndexed { i, t -> r.addView(a.label(15f, TEXT, true).apply { text = t; gravity = Gravity.CENTER; setOnClickListener { paint(i); pick(i) } }, LinearLayout.LayoutParams(0, a.dp(48), 1f).apply { if (i > 0) marginStart = a.dp(8) }) }
        paint(start)
        return r
    }
    companion object { fun page(name: String): JSONObject = JSONObject().put("op", "page").put("name", name) }
}

/** Everything the More tab lists. */
fun pages(a: MainActivity): List<Entry> {
    fun e(group: String, name: String, about: String, words: String, icon: Int, make: () -> Page) = Entry(group, name, about, words, icon) { a.open(make()) }
    return listOf(
        e("Hardware", "Sensors", "Every reading this PC has", "temperatures voltages fans clocks power", R.drawable.tab_sensors) { a.sensorsPage() },
        e("Hardware", "CPU Cores", "How busy each core is, and its clock", "processor usage threads", R.drawable.go_cores) { CoresPage(a) },
        e("Hardware", "System", "What's inside this PC", "specs specifications motherboard bios windows version", R.drawable.go_specs) { SpecsPage(a) },
        e("Hardware", "Storage", "Drive health, SMART life, temps and volumes", "disk ssd nvme hdd smart partitions health space", R.drawable.go_storage) { ListPage(a, "Storage", "storage", listOf("Drives" to 1, "Volumes" to 2)) },
        e("Hardware", "Drivers", "Which drivers this PC uses, and how old they are", "", R.drawable.go_drivers) { ListPage(a, "Drivers", "drivers", listOf("Important" to 1, "Not Microsoft" to 2, "All" to 0)) },
        e("Performance", "Tests", "Checkup, scores and stability tests", "benchmark stress winsat", R.drawable.tab_tests) { a.testsPage() },
        e("Performance", "Game Reports", "FPS and stutters from your past sessions", "history sessions captures frames", R.drawable.go_reports) { ListPage(a, "Game Reports", "reports", listOf("All" to 0, "Sessions" to 1, "Captures" to 2)) },
        e("Performance", "Capture", "Record FPS and stutters while you play", "start stop frames game", R.drawable.go_capture) { CapturePage(a) },
        e("Performance", "Graphics & Power", "Windows' gaming, per-app GPU settings and power plans", "game mode hdr vrr mouse balanced ultimate settings graphics power rebar sam tweaks igpu integrated", R.drawable.go_tweaks) { ListPage(a, "Graphics & Power", "tweaks", listOf("Settings" to 1, "Apps" to 4, "Power Plans" to 2)) },
        e("Windows", "Processes", "What's using your PC right now", "programs tasks task manager", R.drawable.go_procs) { ProcsPage(a) },
        e("Windows", "Services", "What Windows runs in the background", "", R.drawable.go_svcs) { ListPage(a, "Services", "svcs", listOf("All" to 0, "Running" to 1, "Not Microsoft" to 2)) },
        e("Windows", "Startup Apps", "What starts when you sign in to Windows", "boot autostart", R.drawable.go_boots) { ListPage(a, "Startup Apps", "boots", listOf("All" to 0, "Enabled" to 1, "Disabled" to 2)) },
        e("Windows", "Installed Apps", "Everything installed on this PC", "programs software", R.drawable.go_apps) { ListPage(a, "Installed Apps", "apps", listOf("All" to 0, "Desktop" to 1, "Store" to 2)) },
        e("Windows", "Disk Cleanup", "Free up space. Your documents and saves are never touched", "temp files recycle bin shader cache delete", R.drawable.go_clean) { ListPage(a, "Disk Cleanup", "clean", listOf()) },
        e("Windows", "Crash History", "Blue screens and app crashes, and what they mean", "bsod errors", R.drawable.go_crashes) { ListPage(a, "Crash History", "crashes", listOf("All" to 0, "PC" to 1, "Apps" to 2)) },
        e("Network", "Speed Test", "How fast the PC's internet connection is", "download upload ping internet", R.drawable.go_speed) { SpeedPage(a) },
        e("Network", "Network Health", "Router, internet, DNS and cable or Wi-Fi", "ping wifi lag", R.drawable.go_health) { ListPage(a, "Network Health", "health", listOf(), true) },
        e("Network", "Connections", "Which programs are connected, and to where", "ports addresses", R.drawable.go_conns) { ListPage(a, "Connections", "conns", listOf("Connected" to 1, "Waiting" to 2, "All" to 0), true) },
        e("RevoScope", "Undo Changes", "Everything changed with RevoScope, and the way back", "restore revert", R.drawable.go_undo) { ListPage(a, "Undo Changes", "undo", listOf("All" to 0, "Can Undo" to 1)) },
        Entry("RevoScope", "Alerts", "Hear when something is too hot or a test ends", "notifications temperature limit settings", R.drawable.go_alerts) { a.alertsHere() },
        Entry("RevoScope", "App Updates", "Look for a newer version of this app", "version upgrade download check settings", R.drawable.go_updates) { a.updates() },
        e("Sound", "Sound", "The PC's volume, headset, microphone and each program", "audio volume mute speakers headset mic mixer output discord", R.drawable.go_sound) { SoundPage(a) },
        e("Display", "Display", "Brightness, HDR and refresh rate of the PC's monitors", "monitor screen contrast hz hertz fps brightness", R.drawable.go_display) { DisplayPage(a) },
        e("Mouse", "Mouse", "DPI and polling rate of the PC's mouse", "sensitivity dpi hz razer basilisk", R.drawable.go_mouse) { MousePage(a) },
        e("Keyboard", "Keyboard", "Polling rate, Fn-lock and lighting of the PC's keyboard", "keyboard keys polling fn lock backlight rgb logitech razer", R.drawable.go_keyboard) { KeyboardPage(a) },
        e("Power", "Unlock PC", "From this phone, when the PC is locked", "sign in password lock screen login", R.drawable.go_unlock) { UnlockPage(a) },
        e("Power", "Lock, Sleep, Restart, Shut Down", "Each one asks for your fingerprint or PIN", "turn off reboot power", R.drawable.go_power) { powerPage(a) })
}
fun powerPage(a: MainActivity): Page = ListPage(a, "Power", "power", listOf())

class ProcsPage(a: MainActivity) : Page(a, "Processes") {
    private class P(val name: String, val cpu: Double, val gpu: Double, val mem: Double, val key: String, val no: String, val warn: String)
    private var every = listOf<P>(); private var all = listOf<P>(); private var by = 0; private var want = listOf<String>(); private var gpu = false
    private fun size(m: Double) = if (m >= 1024) Reading.f(1, m / 1024) + " GB" else Reading.f(0, m) + " MB"
    private fun g(p: P) = if (gpu) Reading.f(1, p.gpu) + " %" else "-"
    private val adapter = object : BaseAdapter() {
        override fun getCount() = all.size
        override fun getItem(i: Int) = all[i]
        override fun getItemId(i: Int) = i.toLong()
        override fun getView(i: Int, old: View?, parent: ViewGroup): View {
            val v = (old as? LinearLayout) ?: a.row().apply {
                gravity = Gravity.CENTER_VERTICAL; setPadding(a.dp(20), a.dp(8), a.dp(20), a.dp(8))
                addView(a.column().apply { addView(a.label(16f, TEXT).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }); addView(a.label(13f, MUTED).apply { fontFeatureSettings = "tnum" }) }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                addView(a.label(17f, TEXT, true).apply { fontFeatureSettings = "tnum" }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = a.dp(12) })
            }
            val p = all[i]; val c = v.getChildAt(0) as LinearLayout; val cpu = Reading.f(1, p.cpu) + " %"
            (c.getChildAt(0) as TextView).text = p.name
            (c.getChildAt(1) as TextView).text = when (by) { 0 -> "GPU ${g(p)}   Memory ${size(p.mem)}"; 1 -> "CPU $cpu   Memory ${size(p.mem)}"; else -> "CPU $cpu   GPU ${g(p)}" }
            (v.getChildAt(1) as TextView).text = when (by) { 0 -> cpu; 1 -> g(p); else -> size(p.mem) }
            return v
        }
    }
    override val view: View = a.column().apply {
        addView(a.searchBox("Search processes") { want = words(it); sort() }, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(52)).apply { setMargins(a.dp(16), 0, a.dp(16), a.dp(8)) })
        addView(chips(listOf("CPU", "GPU", "Memory"), 0) { by = it; sort() }); addView(banner)
        addView(ListView(a).apply { divider = null; adapter = this@ProcsPage.adapter; setOnItemClickListener { _, _, i, _ -> tap(all[i]) } }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
    }
    init { ask = page("procs") }
    private fun tap(p: P) {
        val b = android.app.AlertDialog.Builder(a).setTitle(p.name).setPositiveButton("Close", null)
        b.setMessage("CPU ${Reading.f(1, p.cpu)} %\nGPU ${g(p)}\nMemory ${size(p.mem)}" + (if (p.no != "") "\n\n" + p.no else if (p.key != "") "\n\nIf you end it: " + p.warn else ""))
        if (p.no == "" && p.key != "") b.setNeutralButton("End Task") { _, _ -> a.change("end", p.key, "End ${p.name}?") { a.reask() } }
        b.show()
    }

    override fun show(o: JSONObject) {
        val d = o.getJSONObject("data"); gpu = d.optBoolean("gpu"); val l = d.getJSONArray("list")
        every = List(l.length()) { val x = l.getJSONArray(it); val n = x.getInt(1); P(x.getString(0) + if (n > 1) " ($n)" else "", x.getDouble(2), x.getDouble(3), x.getDouble(4), x.optString(5), x.optString(6), x.optString(7)) }
        sort()
    }
    private fun sort() { val all = every.filter { p -> want.all { p.name.lowercase().contains(it) } }; this.all = when (by) { 0 -> all.sortedWith(compareByDescending<P> { it.cpu }.thenByDescending { it.mem }); 1 -> all.sortedWith(compareByDescending<P> { it.gpu }.thenByDescending { it.cpu }); else -> all.sortedByDescending { it.mem } }; adapter.notifyDataSetChanged() }
}

class CoresPage(a: MainActivity) : Page(a, "CPU Cores") {
    private val list = a.column().apply { setPadding(a.dp(16), 0, a.dp(16), a.dp(24)) }
    private val total = a.label(15f, MUTED).apply { setPadding(a.dp(4), 0, a.dp(4), a.dp(12)) }
    private val rows = mutableListOf<Triple<TextView, TextView, ProgressBar>>(); private val heads = mutableListOf<TextView>()
    override val view: View = a.column().apply { addView(banner); addView(ScrollView(a).apply { addView(list) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f)) }
    init { ask = page("cores") }

    override fun show(o: JSONObject) {
        val d = o.getJSONObject("data"); val g = d.optJSONArray("groups"); if (g == null) { say("Windows doesn't describe this CPU."); return }
        val groups = List(g.length()) { g.getJSONObject(it) }; val count = groups.sumOf { it.getJSONArray("cores").length() }
        if (rows.size != count || heads.size != groups.size) build(groups)
        val t = "${d.optString("name")}, ${Reading.f(0, d.optDouble("use", 0.0))} % busy"; if (total.text.toString() != t) total.text = t
        var i = 0
        groups.forEachIndexed { k, x ->
            heads[k].text = if (x.isNull("temp")) "" else Reading.f(0, x.getDouble("temp")) + " °C"
            val c = x.getJSONArray("cores"); for (j in 0 until c.length()) c.getJSONArray(j).let { q -> val (clock, use, bar) = rows[i++]; val mhz = q.getDouble(2); clock.text = if (mhz > 0) Reading.f(2, mhz / 1000) + " GHz" else ""; use.text = Reading.f(0, q.getDouble(1)) + " %"; bar.progress = q.getDouble(1).toInt() }
        }
    }
    private fun build(groups: List<JSONObject>) {
        list.removeAllViews(); rows.clear(); heads.clear(); list.addView(total)
        for (x in groups) {
            val box = a.column().apply { background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(16)) }
            val temp = a.label(15f, TEXT, true); heads += temp
            box.addView(a.row().apply { addView(a.label(17f, TEXT, true).apply { text = x.optString("name") }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)); addView(temp) })
            x.optString("detail").takeIf { it != "" && it != "null" }?.let { box.addView(a.label(13f, MUTED).apply { text = it }) }
            val c = x.getJSONArray("cores")
            for (j in 0 until c.length()) {
                val clock = a.label(14f, MUTED).apply { fontFeatureSettings = "tnum" }; val use = a.label(15f, TEXT, true).apply { fontFeatureSettings = "tnum"; gravity = Gravity.END }
                val bar = ProgressBar(a, null, android.R.attr.progressBarStyleHorizontal).apply { max = 100; progressTintList = ColorStateList.valueOf(ACCENT); importantForAccessibility = View.IMPORTANT_FOR_ACCESSIBILITY_NO }
                box.addView(a.row().apply { setPadding(0, a.dp(10), 0, 0); addView(a.label(15f, TEXT).apply { text = "Core ${c.getJSONArray(j).getInt(0)}" }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)); addView(clock); addView(use, LinearLayout.LayoutParams(a.dp(64), WRAP_CONTENT)) })
                box.addView(bar, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT)); rows += Triple(clock, use, bar)
            }
            list.addView(box, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = a.dp(12) })
        }
    }
}

/** Any list the PC sends: search, filter, and tap a line for its details. */
class ListPage(a: MainActivity, title: String, name: String, private val groups: List<Pair<String, Int>>, private val live: Boolean = false) : Page(a, title) {
    private class Item(val name: String, val sub: String, val value: String, val level: Int, val more: String, val group: Int, val key: String, val act: String, val label: String)
    private var all = listOf<Item>(); private var items = listOf<Item>(); private var group = groups.firstOrNull()?.second ?: 0; private val bare = groups.isEmpty(); private var about = ""; private var loaded = false
    private val count = a.label(13f, MUTED).apply { setPadding(a.dp(20), a.dp(8), a.dp(20), a.dp(4)); visibility = View.GONE }
    private val find = android.widget.EditText(a).apply {
        hint = "Search"; setTextColor(TEXT); setHintTextColor(MUTED); textSize = 16f; background = a.box(PANEL, 12, LINE); setPadding(a.dp(16), 0, a.dp(16), 0); isSingleLine = true
        addTextChangedListener(object : android.text.TextWatcher { override fun afterTextChanged(e: android.text.Editable?) { sift() }; override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}; override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {} })
    }
    private val adapter = object : BaseAdapter() {
        override fun getCount() = items.size
        override fun getItem(i: Int) = items[i]
        override fun getItemId(i: Int) = i.toLong()
        override fun getView(i: Int, old: View?, parent: ViewGroup): View {
            val v = (old as? LinearLayout) ?: a.row().apply {
                gravity = Gravity.CENTER_VERTICAL; setPadding(a.dp(20), a.dp(10), a.dp(20), a.dp(10)); minimumHeight = a.dp(56)
                addView(a.column().apply { addView(a.label(16f, TEXT).apply { maxLines = 2; ellipsize = TextUtils.TruncateAt.END }); addView(a.label(13f, MUTED).apply { maxLines = if (bare) 5 else 2; ellipsize = TextUtils.TruncateAt.END }) }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                addView(a.label(14f, TEXT, true).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END; maxWidth = a.dp(120) }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = a.dp(12) })
            }
            val x = items[i]; val c = v.getChildAt(0) as LinearLayout; val sub = c.getChildAt(1) as TextView
            (c.getChildAt(0) as TextView).text = x.name; sub.text = x.sub; sub.visibility = if (x.sub == "") View.GONE else View.VISIBLE
            (v.getChildAt(1) as TextView).apply { text = x.value; setTextColor(when (x.level) { 0 -> GOOD; 1 -> ACCENT; 2 -> HOT; 3 -> MUTED; else -> TEXT }) }
            return v
        }
    }
    override val view: View = a.column().apply {
        if (!bare) addView(find, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(52)).apply { setMargins(a.dp(16), 0, a.dp(16), a.dp(8)) })
        if (!bare) addView(chips(groups.map { it.first }, 0) { group = groups[it].second; sift() }); addView(banner); addView(count)
        addView(ListView(a).apply { divider = null; adapter = this@ListPage.adapter; setOnItemClickListener { _, _, i, _ -> tap(items[i]) } }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
    }
    init { ask = page(name) }
    fun reload() { ask = page(source); a.reask() }
    private val source = name
    private fun tap(x: Item) {
        val b = android.app.AlertDialog.Builder(a).setTitle(x.name).setMessage(x.more).setPositiveButton("Close", null)
        if (x.act != "") b.setNeutralButton(x.label) { _, _ -> a.change(x.act, x.key, if (x.act == "power") "${x.name} the PC?" else "${x.label}: ${x.name}?") { ok -> if (ok) { ask = page(source); a.reask() } } }
        else if (source == "reports" && x.more.isNotEmpty()) b.setNeutralButton("Share") { _, _ ->
            val send = android.content.Intent(android.content.Intent.ACTION_SEND).setType("text/plain")
                .putExtra(android.content.Intent.EXTRA_SUBJECT, x.name)
                .putExtra(android.content.Intent.EXTRA_TEXT, x.name + "\n\n" + x.more)
            a.startActivity(android.content.Intent.createChooser(send, "Share report"))
        }
        b.show()
    }

    override fun show(o: JSONObject) {
        val d = o.getJSONObject("data"); if (d.optBoolean("wait")) { if (!loaded) say(if (bare) "Checking..." else "The PC is reading the list..."); return }
        if (!live) { ask = null; a.reask() }; loaded = true; about = d.optString("about"); val l = d.getJSONArray("rows")   // read once. Opening the page again reads it again
        all = List(l.length()) { l.getJSONArray(it).let { x -> Item(x.getString(0), x.optString(1), x.optString(2), x.getInt(3), x.optString(4), x.getInt(5), x.optString(6), x.optString(7), x.optString(8).ifEmpty { "Change" }) } }
        d.optString("note").takeIf { it != "" }?.let { say("The PC couldn't read this list: $it") }
        sift()
    }
    private fun sift() {
        if (!loaded) return
        val w = find.text.toString().trim().lowercase().split(' ').filter { it != "" }
        items = all.filter { x -> (group == 0 || x.group and group != 0) && w.all { (x.name + " " + x.sub + " " + x.more).lowercase().contains(it) } }
        val n = if (bare) "" else if (all.isEmpty()) "Nothing here" else if (items.isEmpty()) "Nothing matches" else if (items.size == all.size) "${all.size} in total" else "${items.size} of ${all.size}"
        val t = listOf(about, n).filter { it != "" }.joinToString("\n\n"); if (count.text.toString() != t) count.text = t; count.visibility = View.VISIBLE
        adapter.notifyDataSetChanged()
    }
}

class SpecsPage(a: MainActivity) : Page(a, "System") {
    private val list = a.column().apply { setPadding(a.dp(16), 0, a.dp(16), a.dp(24)) }
    override val view: View = a.column().apply { addView(banner); addView(ScrollView(a).apply { addView(list) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f)) }
    init { ask = page("specs") }

    override fun show(o: JSONObject) {
        val d = o.getJSONObject("data"); if (d.optBoolean("wait")) { say("The PC is reading its hardware..."); return }
        ask = null; a.reask()   // this doesn't change while you look
        val s = d.getJSONArray("sections"); list.removeAllViews()
        for (i in 0 until s.length()) {
            val x = s.getJSONObject(i); val box = a.column().apply { background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(16)) }
            box.addView(a.label(17f, ACCENT, true).apply { text = x.getString("title") }); val l: JSONArray = x.getJSONArray("lines")
            for (j in 0 until l.length()) l.getJSONArray(j).let { q -> box.addView(a.label(13f, MUTED).apply { text = q.getString(0); setPadding(0, a.dp(10), 0, 0) }); box.addView(a.label(16f, TEXT).apply { text = q.optString(1); setTextIsSelectable(true) }) }
            list.addView(box, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = a.dp(12) })
        }
    }
}

/** One reading over the last minutes or hours. */
class GraphPage(a: MainActivity, private val r: Reading, about: String) : Page(a, r.label) {
    private val mins = intArrayOf(10, 60, 360); private var span = 0
    private val now = a.label(34f, TEXT, true).apply { fontFeatureSettings = "tnum"; text = r.text() }
    private val chart = Chart(a) { r.text(it) }
    private val facts = a.label(15f, TEXT).apply { fontFeatureSettings = "tnum" }
    override val view: View = ScrollView(a).apply {
        addView(a.column().apply {
            addView(a.column().apply { setPadding(a.dp(20), 0, a.dp(20), a.dp(16)); addView(a.label(14f, MUTED).apply { text = about }); addView(now) })
            addView(chips(listOf("10 min", "1 hour", "6 hours"), 0) { span = it; pick() })
            addView(banner)
            addView(chart, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(260)).apply { setMargins(a.dp(16), a.dp(4), a.dp(16), a.dp(12)) })
            addView(facts.apply { setPadding(a.dp(20), 0, a.dp(20), 0) })
            addView(a.label(13f, MUTED).apply { text = "The PC keeps up to 6 hours while Phone Access is on, with one value every 10 seconds. Touch the graph to read a value."; setPadding(a.dp(20), a.dp(12), a.dp(20), a.dp(24)) })
        })
    }
    init { pick(false) }
    private fun pick(send: Boolean = true) { ask = JSONObject().put("op", "history").put("id", r.id).put("mins", mins[span]); if (send) { say("Loading..."); a.reask() } }

    override fun snap(s: Snap) { s.find(r.id)?.let { now.text = it.text() } }
    override fun show(o: JSONObject) {
        val p = o.getJSONArray("points"); val v = FloatArray(p.length()) { if (p.isNull(it)) Float.NaN else p.getDouble(it).toFloat() }
        chart.show(v, mins[span])
        if (o.isNull("low")) { facts.text = ""; say("No history yet. It starts filling once Phone Access is on."); return }
        facts.text = "Low ${r.text(o.getDouble("low"))}     High ${r.text(o.getDouble("high"))}     Average ${r.text(o.getDouble("avg"))}"
        chart.contentDescription = "Graph of ${r.label}. " + facts.text
    }
}

class Chart(c: Context, private val words: (Double) -> String) : View(c) {
    private var v = FloatArray(0); private var mins = 10; private var at = -1f
    private val d = resources.displayMetrics.density
    private val line = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = ACCENT; style = Paint.Style.STROKE; strokeWidth = 2 * d; strokeJoin = Paint.Join.ROUND; strokeCap = Paint.Cap.ROUND }
    private val grid = Paint().apply { color = LINE; strokeWidth = d }
    private val ink = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = MUTED; textSize = 12 * resources.displayMetrics.scaledDensity }
    private val back = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = PANEL }
    private val dot = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = Color.WHITE }
    private val path = Path()

    fun show(p: FloatArray, m: Int) { v = p; mins = m; invalidate() }
    private fun ago(m: Double) = if (m < 1) "Now" else if (m < 90) "${Math.round(m)} min ago" else Reading.f(1, m / 60).removeSuffix(".0") + " h ago"

    override fun onDraw(g: Canvas) {
        g.drawRoundRect(0f, 0f, width.toFloat(), height.toFloat(), 16 * d, 16 * d, back)
        val ok = v.filter { !it.isNaN() }; if (ok.isEmpty()) return
        var lo = ok.min(); var hi = ok.max(); val pad = maxOf((hi - lo) * 0.12f, Math.abs(hi) * 0.01f, 0.01f); lo = if (lo >= 0) maxOf(0f, lo - pad) else lo - pad; hi += pad
        val left = 12 * d; val right = width - 12 * d; val top = 26 * d; val bottom = height - 28 * d
        fun y(x: Float) = bottom - (x - lo) / (hi - lo) * (bottom - top)
        fun x(i: Int) = if (v.size < 2) right else left + (right - left) * i / (v.size - 1)
        for (k in 0..2) { val q = lo + (hi - lo) * k / 2; g.drawLine(left, y(q), right, y(q), grid); g.drawText(words(q.toDouble()), left, y(q) - 4 * d, ink) }
        path.reset(); var pen = false
        for (i in v.indices) { if (v[i].isNaN()) { pen = false; continue }; if (pen) path.lineTo(x(i), y(v[i])) else { path.moveTo(x(i), y(v[i])); if (i == v.lastIndex || v[i + 1].isNaN()) g.drawCircle(x(i), y(v[i]), 1.5f * d, line) }; pen = true }
        g.drawPath(path, line)
        val base = height - 10 * d; g.drawText(ago(mins.toDouble()), left, base, ink); g.drawText("Now", right - ink.measureText("Now"), base, ink)
        if (at >= 0) {
            val i = Math.round((at - left) / (right - left) * (v.size - 1)).coerceIn(0, v.lastIndex); if (v[i].isNaN()) return
            g.drawLine(x(i), top, x(i), bottom, grid.apply { color = MUTED }); grid.color = LINE; g.drawCircle(x(i), y(v[i]), 4 * d, dot)
            val t = words(v[i].toDouble()) + ", " + ago(mins * (1 - i / (v.size - 1).coerceAtLeast(1).toDouble())); val w = ink.measureText(t); ink.color = TEXT
            g.drawText(t, (x(i) - w / 2).coerceIn(left, maxOf(left, right - w)), 16 * d, ink); ink.color = MUTED
        }
    }

    override fun onTouchEvent(e: MotionEvent): Boolean {
        when (e.actionMasked) { MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE -> { parent.requestDisallowInterceptTouchEvent(true); at = e.x }; MotionEvent.ACTION_UP -> { at = -1f; performClick() }; MotionEvent.ACTION_CANCEL -> at = -1f }
        invalidate(); return true
    }
    override fun performClick(): Boolean { super.performClick(); return true }
}
