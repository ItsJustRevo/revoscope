package com.itsjustrevo.revoscope

import android.app.Activity
import android.app.AlertDialog
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.content.Intent
import android.content.res.ColorStateList
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.text.Editable
import android.text.TextUtils
import android.text.TextWatcher
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowInsets
import android.view.WindowManager
import android.widget.BaseAdapter
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.PopupMenu
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import com.google.mlkit.vision.barcode.common.Barcode
import org.json.JSONObject
import com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning
import kotlin.concurrent.thread

internal var PANEL = 0xFF1A1628.toInt()
internal var LINE = 0xFF2F2945.toInt()
internal var TEXT = 0xFFECEAF4.toInt()
internal var MUTED = 0xFFA9A4BC.toInt()
internal var RAISED = 0xFF2A2440.toInt()
internal var DIM = 0xFF4A3218.toInt()
internal var ACCENT = 0xFFF2A33A.toInt()
internal const val HOT = 0xFFFF7A6B.toInt()
internal const val GOOD = 0xFF6FD39A.toInt()

class MainActivity : Activity() {
    private var pc: Pc? = null
    private var reader: Reader? = null
    private var snap: Snap? = null
    private var shown = false
    private var busy = false
    private var linked = false
    private var tab = 0

    private lateinit var body: FrameLayout
    private lateinit var name: TextView
    private lateinit var status: TextView
    private lateinit var menu: TextView
    private lateinit var tabs: LinearLayout
    private lateinit var root: LinearLayout
    private val edge = IntArray(4)
    private lateinit var note: TextView
    private lateinit var news: TextView
    private lateinit var lockBar: TextView
    private var lockState = ""
    private lateinit var welcome: View
    private lateinit var scan: TextView
    private lateinit var hint: TextView
    private lateinit var live: LivePage
    private lateinit var sensors: SensorPage
    private lateinit var dash: LivePage
    private lateinit var reports: ReportsTab
    private lateinit var tests: TestsPage
    private lateinit var more: MorePage
    private lateinit var back: TextView
    private lateinit var seek: ImageView; private lateinit var loud: ImageView
    private lateinit var holder: FrameLayout
    private var sub: Page? = null
    private var onBack: Any? = null

    internal fun dp(n: Int) = (n * resources.displayMetrics.density + 0.5f).toInt()
    internal fun label(size: Float, color: Int, bold: Boolean = false) = TextView(this).apply { textSize = size; setTextColor(color); if (bold) typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL) }
    internal fun box(color: Int, radius: Int, line: Int = 0) = GradientDrawable().apply { setColor(color); cornerRadius = dp(radius).toFloat(); if (line != 0) setStroke(dp(1), line) }
    internal fun wide() = resources.configuration.run { screenWidthDp > screenHeightDp }
    internal fun column() = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
    internal fun row() = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
    internal fun press(v: View, back: GradientDrawable) { v.background = RippleDrawable(ColorStateList.valueOf(0x33FFFFFF), back, box(Color.WHITE, 12)); v.isClickable = true; v.isFocusable = true }

    override fun onCreate(state: Bundle?) {
        Looks.apply(this)
        super.onCreate(state)
        tab = state?.getInt("tab") ?: 0
        pc = Pc.load(this)
        root = column()
        root.setOnApplyWindowInsetsListener { _, i ->
            if (Build.VERSION.SDK_INT >= 30) { val b = i.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout() or WindowInsets.Type.ime()); edge[0] = b.left; edge[1] = b.top; edge[2] = b.right; edge[3] = b.bottom }
            else { @Suppress("DEPRECATION") val b = intArrayOf(i.systemWindowInsetLeft, i.systemWindowInsetTop, i.systemWindowInsetRight, i.systemWindowInsetBottom); b.copyInto(edge) }
            edges(); i
        }

        val head = row().apply { gravity = Gravity.CENTER_VERTICAL; if (wide()) setPadding(dp(8), 0, dp(8), dp(4)) else setPadding(dp(8), dp(12), dp(8), dp(8)) }
        back = label(26f, TEXT).apply { text = "\u2039"; gravity = Gravity.CENTER; contentDescription = "Back"; press(this, box(Color.TRANSPARENT, 12)); setOnClickListener { close() } }
        head.addView(back, LinearLayout.LayoutParams(dp(48), dp(48)))
        val names = column().apply { setPadding(dp(12), 0, 0, 0) }
        name = label(22f, TEXT, true).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }
        status = label(14f, MUTED)
        names.addView(name); names.addView(status)
        head.addView(names, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
        menu = label(24f, TEXT).apply { text = "⋮"; gravity = Gravity.CENTER; contentDescription = "More options"; press(this, box(Color.TRANSPARENT, 12)); setOnClickListener { options() } }
        seek = ImageView(this).apply { setImageResource(R.drawable.search); scaleType = ImageView.ScaleType.CENTER; contentDescription = "Search"; press(this, box(Color.TRANSPARENT, 12)); setOnClickListener { search() } }
        loud = ImageView(this).apply { setImageResource(R.drawable.go_sound); imageTintList = ColorStateList.valueOf(TEXT); scaleType = ImageView.ScaleType.CENTER; contentDescription = "Sound"; press(this, box(Color.TRANSPARENT, 12)); setOnClickListener { open(SoundPage(this@MainActivity)) } }; head.addView(loud, LinearLayout.LayoutParams(dp(48), dp(48))); head.addView(seek, LinearLayout.LayoutParams(dp(48), dp(48)))
        head.addView(menu, LinearLayout.LayoutParams(dp(48), dp(48)))
        root.addView(head)

        tabs = row().apply { setBackgroundColor(PANEL) }
        listOf("Dashboard" to R.drawable.tab_dash, "Live" to R.drawable.tab_live, "Reports" to R.drawable.go_reports, "More" to R.drawable.tab_more).forEachIndexed { i, (t, icon) ->
            tabs.addView((if (wide()) row() else column()).apply {
                gravity = Gravity.CENTER; press(this, box(Color.TRANSPARENT, 12)); setOnClickListener { go(i, 0) }
                addView(ImageView(this@MainActivity).apply { setImageResource(icon) }, LinearLayout.LayoutParams(dp(24), dp(24)))
                addView(label(13f, MUTED, true).apply { text = t; maxLines = 1; if (wide()) setPadding(dp(8), 0, 0, 0) else setPadding(0, dp(3), 0, 0) }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT))
            }, LinearLayout.LayoutParams(0, dp(if (wide()) 48 else 58), 1f))
        }
        note = label(15f, TEXT).apply { background = box(PANEL, 12, ACCENT); setPadding(dp(16), dp(12), dp(16), dp(12)); accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE }
        root.addView(note, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { setMargins(dp(16), 0, dp(16), dp(8)) })

        news = label(15f, ACCENT, true).apply { gravity = Gravity.CENTER_VERTICAL; setPadding(dp(16), 0, dp(16), 0); press(this, box(PANEL, 12, LINE)); setOnClickListener { updates() } }
        root.addView(news, LinearLayout.LayoutParams(MATCH_PARENT, dp(48)).apply { setMargins(dp(16), 0, dp(16), dp(8)) })

        lockBar = label(17f, 0xFF1B1206.toInt(), true).apply { gravity = Gravity.CENTER; press(this, box(ACCENT, 12)); setOnClickListener { if (lockState == "setup") open(UnlockPage(this@MainActivity)) else locker { l, p -> l.unlock(p) { reask() } } } }
        root.addView(lockBar, LinearLayout.LayoutParams(MATCH_PARENT, dp(56)).apply { setMargins(dp(16), 0, dp(16), dp(8)) })

        dash = LivePage(this, true); live = LivePage(this); reports = ReportsTab(this); sensors = SensorPage(); tests = TestsPage(this) { reader?.order(it) }; more = MorePage(this); holder = FrameLayout(this); welcome = welcomePage()
        body = FrameLayout(this)
        for (v in listOf(dash.view, live.view, reports.view, more.view, holder, welcome)) body.addView(v, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        root.addView(body, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f)); root.addView(tabs)
        setContentView(root)
        draw()
        if (state == null) wanted(intent)
    }
    // ---- swiping between the tabs ----
    private var downX = 0f
    private var downY = 0f
    private var swipe = -1   // -1 not a swipe, 0 not known yet, 1 swiping
    private fun go(i: Int, from: Int) { if (tab == i) return; tab = i; draw(); slide(tabView(), from); if (i == 2) reports.refresh() }
    /** A sideways swipe moves to the next tab. Only on the four tabs themselves, not on a page opened on top of them. */
    override fun dispatchTouchEvent(e: android.view.MotionEvent): Boolean {
        when (e.actionMasked) {
            android.view.MotionEvent.ACTION_DOWN -> {
                downX = e.x; downY = e.y
                val r = android.graphics.Rect()
                swipe = if (sub == null && tabs.visibility == View.VISIBLE && body.getGlobalVisibleRect(r) && r.contains(e.x.toInt(), e.y.toInt())) 0 else -1
            }
            android.view.MotionEvent.ACTION_POINTER_DOWN -> if (swipe == 0) swipe = -1
            android.view.MotionEvent.ACTION_MOVE -> if (swipe == 0) {
                val x = kotlin.math.abs(e.x - downX); val y = kotlin.math.abs(e.y - downY); val slop = android.view.ViewConfiguration.get(this).scaledTouchSlop
                if (y > slop && y >= x) swipe = -1
                else if (x > slop && x > y * 1.5f) {
                    swipe = 1
                    // let go of whatever is under the finger, so it isn't tapped too
                    val c = android.view.MotionEvent.obtain(e); c.action = android.view.MotionEvent.ACTION_CANCEL; super.dispatchTouchEvent(c); c.recycle()
                }
            }
            android.view.MotionEvent.ACTION_UP -> if (swipe == 1) {
                val x = e.x - downX
                val i = tab + if (x < 0) 1 else -1
                if (kotlin.math.abs(x) > dp(60).toFloat() && i in 0..3) go(i, if (x < 0) 1 else -1)
            }
        }
        return swipe == 1 || super.dispatchTouchEvent(e)
    }

    /** Keeps clear of the phone's own bars. The tabs run down to the edge of the screen. */
    private fun edges() { val on = tabs.visibility == View.VISIBLE; root.setPadding(edge[0], edge[1], edge[2], if (on) 0 else edge[3]); tabs.setPadding(dp(8), if (wide()) 0 else dp(4), dp(8), (if (wide()) 0 else dp(4)) + if (on) edge[3] else 0) }
    override fun onNewIntent(i: Intent) { super.onNewIntent(i); wanted(i) }
    private fun wanted(i: Intent?) { if (i?.getBooleanExtra("updates", false) == true) updates() }

    // ---- updates of this app
    internal fun updates() { if (sub !is UpdatePage) open(UpdatePage(this)) }
    private fun lookForUpdates() {
        Updates.opened(this)
        Updates.seen = { (sub as? UpdatePage)?.draw(); offer() }; Updates.seen?.invoke(); Updates.match(this)
        if (Updates.due(this)) Updates.check(applicationContext, true)
    }
    private fun offer() { val r = if (sub == null) Updates.found(this) else null; news.visibility = if (r != null) View.VISIBLE else View.GONE; if (r != null) news.text = "RevoScope ${r.v} is available. Tap to get it." }

    override fun onDestroy() { dash.close(); super.onDestroy() }
    override fun onSaveInstanceState(o: Bundle) { super.onSaveInstanceState(o); o.putInt("tab", tab) }
    override fun onStart() { super.onStart(); shown = true; watchingTests = sub?.ask?.optString("op") == "test"; connect(); AlertService.clearExited(this); AlertService.match(this); lookForUpdates() }
    override fun onStop() { super.onStop(); shown = false; Updates.seen = null; watchingTests = false; reader?.finish(); reader = null; tests.connected(false) }

    private fun connect() {
        reader?.finish(); reader = null
        val p = pc ?: return
        if (!shown) return
        lateinit var r: Reader
        r = Reader(applicationContext, p) { s, x -> runOnUiThread { if (reader === r) got(s, x) } }.apply { seen = { q, o, bad -> runOnUiThread { if (reader === r) { if (q.optString("op") == "test") tests.got(o?.optJSONObject("data"), bad); sub?.got(q, o, bad); if (sub == null && tab == 2) reports.got(q, o, bad); if (sub == null && tab == 0) dash.got(q, o); if (q.optString("op") == "unlock") lockSeen(o) } } } }
        r.look(asks())
        reader = r; r.start()
    }

    private fun got(s: PcState, x: Snap?) {
        if (x != null) { snap = x; pc = Pc.load(this) ?: pc }
        if (linked != (s == PcState.LIVE)) { linked = !linked; awake() }
        status.text = when (s) { PcState.LIVE -> "Live"; PcState.CONNECTING -> "Connecting..."; PcState.REMOVED -> "Not paired anymore"; PcState.SENSORS -> "No new readings"; PcState.LOST -> "Not connected" }
        status.setTextColor(if (s == PcState.LIVE) GOOD else MUTED)
        note.text = when (s) {
            PcState.LOST -> "Can't reach the PC. Check that it's on, that Phone Access is on in RevoScope, and that this phone is on your home Wi-Fi." + if (snap != null) " These readings are old." else ""
            PcState.REMOVED -> "This phone was removed in RevoScope. To pair it again, open the menu and tap Pair again."
            PcState.SENSORS -> "The PC is connected, but RevoScope's sensors aren't answering."
            else -> ""
        }
        note.visibility = if (note.text.isEmpty()) View.GONE else View.VISIBLE
        if (s != PcState.LIVE && s != PcState.SENSORS) lockSeen(null)
        body.alpha = if (s == PcState.LIVE || s == PcState.CONNECTING || sub is UpdatePage) 1f else 0.5f
        tests.connected(s == PcState.LIVE || s == PcState.SENSORS)
        if (x != null) fill()
    }

    // ---- pages on top of the tabs
    private fun asks(): JSONObject? = sub.let { if (it != null) it.ask else if (tab == 2) reports.ask() else (if (tab == 0) dash.ask else null) ?: JSONObject().put("op", "unlock") }
    internal fun reask() { reader?.look(asks()) }
    private val changer by lazy { Changer(this) }
    internal fun change(what: String, id: String, title: String, done: (Boolean) -> Unit) { pc?.let { changer.run(it, what, id, title, done) } }
    // ---- Unlock PC: a button on the main screen while the PC is locked
    private val lock by lazy { Locker(this, changer) }
    internal fun locker(go: (Locker, Pc) -> Unit) { pc?.let { go(lock, it) } }
    private fun lockSeen(o: JSONObject?) { lockState = when (o?.optString("unlock")) { "setup" -> "setup"; "on" -> if (o.optBoolean("locked")) "locked" else ""; else -> "" }; offerLock() }
    private fun offerLock() { more.locked(lockState); lockBar.visibility = if (pc != null && sub == null && tab < 2 && lockState != "") View.VISIBLE else View.GONE; val t = if (lockState == "setup") "Set Up Unlock PC" else "Unlock PC"; if (lockBar.text.toString() != t) lockBar.text = t }
    internal fun order(q: JSONObject) { reader?.order(q) }
    private fun search() {
        fun test(name: String, about: String, words: String) = Entry("Tests", name, about, words) { open(testsPage()) }
        open(SearchPage(this, pages(this) + listOf(test("PC Checkup", "Finds speed this PC is losing", "test"), test("Performance Score", "How fast this PC is", "test benchmark"), test("Windows Score", "Windows' own test", "winsat experience index benchmark"), test("Stability Test", "Finds a core that makes mistakes", "test stress curve optimizer"), Entry("RevoScope", "Discord", "Questions, ideas and bug reports", "community chat help support") { discord() }, Entry("RevoScope", "Exit", "Close RevoScope and pause background alerts", "quit close stop exit") { askExit() })) { r, about -> history(r, about) })
    }
    internal fun testsPage(): Page = HeldPage(this, "Tests", tests.view, JSONObject().put("op", "test").put("do", "state"))
    internal fun sensorsPage(): Page = HeldPage(this, "Sensors", sensors.view, null) { sensors.show(it.hardware) }
    internal fun open(p: Page) { sub?.closed(); sub = p; holder.removeAllViews(); holder.addView(p.view); draw(); slide(holder, 1); snap?.let { p.snap(it) } }
    private fun close() { sub?.closed(); sub = null; holder.removeAllViews(); draw(); slide(tabView(), -1) }
    private fun tabView() = listOf(dash.view, live.view, reports.view, more.view)[tab]
    /** Pages come in from the right, and the page under them comes back from the left. 0 only fades, for the tabs. */
    private fun slide(v: View, from: Int) { v.animate().cancel(); v.alpha = 0f; v.translationX = dp(40).toFloat() * from; v.animate().alpha(1f).translationX(0f).setDuration(if (from == 0) 120 else 200).start() }
    internal fun history(r: Reading?, about: String) { if (r != null && r.value != null) open(GraphPage(this, r, about)) }
    @android.annotation.SuppressLint("GestureBackNavigation")   // Android 13 and later use catchBack below
    @Deprecated("Used before Android 13") override fun onBackPressed() { if (sub != null) close() else @Suppress("DEPRECATION") super.onBackPressed() }
    private fun catchBack(on: Boolean) {   // only while a page is open, so the phone's own way out of the app stays as it is
        if (Build.VERSION.SDK_INT < 33 || on == (onBack != null)) return
        if (on) onBack = android.window.OnBackInvokedCallback { close() }.also { onBackInvokedDispatcher.registerOnBackInvokedCallback(android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, it) }
        else { onBackInvokedDispatcher.unregisterOnBackInvokedCallback(onBack as android.window.OnBackInvokedCallback); onBack = null }
    }

    private fun fill() { val x = snap ?: return; sub?.let { it.snap(x); return }; when (tab) { 0 -> dash.show(x.cards(), x.hardware); 1 -> live.show(x.cards(), x.hardware) } }

    private fun draw() {
        val on = pc != null; if (!on && sub !is UpdatePage) { sub = null; holder.removeAllViews() }
        val top = on && sub == null
        name.text = sub?.title ?: pc?.name ?: "RevoScope"; back.visibility = if (sub != null) View.VISIBLE else View.GONE; catchBack(sub != null)
        if (!on) { note.visibility = View.GONE; body.alpha = 1f } else if (sub is UpdatePage) body.alpha = 1f
        offer(); offerLock(); awake()
        status.visibility = if (on) View.VISIBLE else View.GONE
        menu.visibility = if (on) View.VISIBLE else View.GONE
        seek.visibility = if (on && sub !is SearchPage) View.VISIBLE else View.GONE; loud.visibility = if (on && sub !is SoundPage) View.VISIBLE else View.GONE
        tabs.visibility = if (top) View.VISIBLE else View.GONE; edges()
        if (note.text.isEmpty()) note.visibility = View.GONE
        for (i in 0 until tabs.childCount) (tabs.getChildAt(i) as LinearLayout).apply { val me = i == tab; isSelected = me; val c = if (me) ACCENT else MUTED; (getChildAt(0) as ImageView).imageTintList = ColorStateList.valueOf(c); (getChildAt(1) as TextView).setTextColor(c) }
        welcome.visibility = if (on || sub != null) View.GONE else View.VISIBLE
        holder.visibility = if (sub != null) View.VISIBLE else View.GONE
        more.view.visibility = if (top && tab == 3) View.VISIBLE else View.GONE
        if (top && tab == 0 && dash.view.visibility != View.VISIBLE) dash.again()
        dash.view.visibility = if (top && tab == 0) View.VISIBLE else View.GONE
        live.view.visibility = if (top && tab == 1) View.VISIBLE else View.GONE
        reports.view.visibility = if (top && tab == 2) View.VISIBLE else View.GONE
        reask()
        watchingTests = shown && sub?.ask?.optString("op") == "test"
        fill()
    }

    // ---- pairing
    private fun welcomePage(): View {
        val c = column().apply { setPadding(dp(24), dp(24), dp(24), dp(24)) }
        c.addView(label(26f, TEXT, true).apply { text = "Pair with your PC" })
        c.addView(label(16f, MUTED).apply { text = "See your PC's temperatures, speeds and FPS here while you're at home."; setPadding(0, dp(8), 0, dp(20)) })
        listOf("On the PC, open RevoScope and click Phone Access.", "Click Turn On, then Pair a Phone.", "Scan the code it shows.").forEachIndexed { i, t ->
            c.addView(row().apply {
                setPadding(0, dp(6), 0, dp(6))
                addView(label(16f, ACCENT, true).apply { text = "${i + 1}" }, LinearLayout.LayoutParams(dp(28), WRAP_CONTENT))
                addView(label(16f, TEXT).apply { text = t }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            })
        }
        scan = label(17f, 0xFF1B1206.toInt(), true).apply { text = "Scan code"; gravity = Gravity.CENTER; press(this, box(ACCENT, 12)); setOnClickListener { scan() } }
        c.addView(scan, LinearLayout.LayoutParams(MATCH_PARENT, dp(56)).apply { topMargin = dp(24) })
        hint = label(15f, HOT).apply { setPadding(0, dp(16), 0, 0); accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE }
        c.addView(hint)
        c.addView(label(15f, MUTED, true).apply { text = "App updates"; gravity = Gravity.CENTER; press(this, box(Color.TRANSPARENT, 12)); setOnClickListener { updates() } }, LinearLayout.LayoutParams(MATCH_PARENT, dp(48)).apply { topMargin = dp(12) })
        c.addView(label(15f, MUTED, true).apply { text = "Exit"; gravity = Gravity.CENTER; press(this, box(Color.TRANSPARENT, 12)); setOnClickListener { askExit() } }, LinearLayout.LayoutParams(MATCH_PARENT, dp(48)).apply { topMargin = dp(4) })
        return ScrollView(this).apply { addView(c) }
    }

    private fun scan() {
        if (busy) return
        hint.text = ""
        val o = GmsBarcodeScannerOptions.Builder().setBarcodeFormats(Barcode.FORMAT_QR_CODE).build()
        GmsBarcodeScanning.getClient(this, o).startScan()
            .addOnSuccessListener { b -> val q = PairCode.parse(b.rawValue ?: ""); if (q == null) hint.text = "That isn't a RevoScope code. Scan the one on the Phone Access page." else pair(q) }
            .addOnFailureListener { hint.text = "The scanner isn't ready yet. Google Play services may still be downloading it, so try again in a minute." }
    }

    private fun pair(q: PairCode) {
        busy = true; scan.text = "Pairing..."
        val phone = Settings.Global.getString(contentResolver, Settings.Global.DEVICE_NAME) ?: Build.MODEL
        thread {
            var bad = ""; var p: Pc? = null
            try { p = Conn.pair(q, phone) }
            catch (e: Refused) { bad = "The PC didn't accept that code. Each one works once and for three minutes. Click Pair a Phone again for a new one." }
            catch (e: Exception) { bad = "Can't reach the PC. Check that this phone is on the same home network, then scan again." }
            runOnUiThread { busy = false; scan.text = "Scan code"; hint.text = bad; if (p != null) { p.save(this); pc = p; snap = null; note.text = ""; draw(); connect(); AlertService.match(this) } }
        }
    }

    /** The screen stays on in Live while the PC answers, and on every page if chosen in the menu. */
    private fun awake() {
        val p = getPreferences(MODE_PRIVATE)
        if (p.getBoolean("on", false) || linked && pc != null && tab < 2 && sub == null && p.getBoolean("onLive", true)) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
    }

    private fun options() {
        val p = getPreferences(MODE_PRIVATE); val on = p.getBoolean("on", false); val onLive = p.getBoolean("onLive", true)
        PopupMenu(this, menu, Gravity.END).apply {
            getMenu().add(0, 5, 0, "Keep screen on in Live").apply { isCheckable = true; isChecked = on || onLive; isEnabled = !on }
            getMenu().add(0, 1, 1, "Keep screen on everywhere").apply { isCheckable = true; isChecked = on }
            getMenu().add(0, 7, 2, "Theme")
            getMenu().add(0, 3, 2, "Alerts")
            getMenu().add(0, 4, 3, "App updates")
            getMenu().add(0, 2, 4, "Pair again")
            getMenu().add(0, 6, 5, "Exit")
            setOnMenuItemClickListener {
                if (it.itemId == 1) { p.edit().putBoolean("on", !on).apply(); awake() }
                else if (it.itemId == 5) { p.edit().putBoolean("onLive", !onLive).apply(); awake() }
                else if (it.itemId == 7) Looks.choose(this@MainActivity)
                else if (it.itemId == 3) alerts()
                else if (it.itemId == 4) updates()
                else if (it.itemId == 6) askExit()
                else AlertDialog.Builder(this@MainActivity).setTitle("Pair again?").setMessage("This phone forgets ${pc?.name} until you scan a new code.")
                    .setPositiveButton("Forget") { _, _ -> reader?.finish(); reader = null; Pc.forget(this@MainActivity); AlertService.match(this@MainActivity); pc = null; tests.connected(false); tests.clear(); snap = null; note.text = ""; draw() }.setNegativeButton("Cancel", null).show()
                true
            }
            show()
        }
    }

    internal fun askExit() {
        val alertsOn = pc != null && AlertSettings.load(this).on && AlertService.allowed(this)
        val msg = if (alertsOn) "Close RevoScope and stop background alerts until you open the app again?"
        else "Close RevoScope?"
        AlertDialog.Builder(this)
            .setTitle("Exit RevoScope?")
            .setMessage(msg)
            .setPositiveButton("Exit") { _, _ -> exitApp() }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private fun exitApp() {
        shown = false
        Updates.seen = null
        watchingTests = false
        reader?.finish(); reader = null
        tests.connected(false)
        window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        AlertService.stopForExit(this)
        finishAndRemoveTask()
    }

    // ---- alerts
    internal fun discord() { try { startActivity(Intent(Intent.ACTION_VIEW, android.net.Uri.parse("https://discord.gg/P2dc452cVe"))) } catch (e: Exception) { AlertDialog.Builder(this).setTitle("Discord").setMessage("This phone has no app to open the link with.").setPositiveButton("OK", null).show() } }
    internal fun alertsHere() { if (sub != null) close(); alerts() }
    private fun alerts() {
        val now = AlertSettings.load(this)
        var cpu = now.cpu; var gpu = now.gpu; var battery = now.battery
        val c = column().apply { setPadding(dp(24), dp(12), dp(24), 0) }
        fun switch(t: String, on: Boolean) = Switch(this).apply { text = t; textSize = 16f; isChecked = on; minHeight = dp(48); c.addView(this, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT)) }
        val on = switch("Send alerts to this phone", now.on)
        val tests = switch("When a test ends", now.tests)
        fun limit(name: String, start: Int, unit: String, picks: IntArray, set: (Int) -> Unit) {
            fun words(n: Int) = if (n == 0) "Off" else "$n $unit"
            val v = label(16f, ACCENT, true).apply { text = words(start) }
            c.addView(row().apply {
                gravity = Gravity.CENTER_VERTICAL; minimumHeight = dp(48); press(this, box(Color.TRANSPARENT, 8))
                addView(label(16f, TEXT).apply { text = name }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)); addView(v)
                setOnClickListener { AlertDialog.Builder(this@MainActivity).setTitle(name).setItems(picks.map { words(it) }.toTypedArray()) { _, i -> set(picks[i]); v.text = words(picks[i]) }.show() }
            }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        }
        val hot = intArrayOf(0, 70, 75, 80, 85, 90, 95)
        limit("CPU too hot", cpu, "°C", hot) { cpu = it }
        limit("GPU too hot", gpu, "°C", hot) { gpu = it }
        limit("Wireless battery low", battery, "%", intArrayOf(0, 10, 15, 20, 25, 30, 40)) { battery = it }
        c.addView(label(14f, MUTED).apply { text = "Works while this phone is on your home Wi-Fi. Android keeps a small silent notification while alerts are on. Test alerts need RevoScope open or in the tray on the PC."; setPadding(0, dp(12), 0, 0) })
        AlertDialog.Builder(this).setTitle("Alerts").setView(ScrollView(this).apply { addView(c) }).setNegativeButton("Cancel", null).setPositiveButton("Save") { _, _ ->
            AlertSettings(on.isChecked, cpu, gpu, tests.isChecked, battery).save(this)
            if (on.isChecked && !AlertService.allowed(this) && Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf(android.Manifest.permission.POST_NOTIFICATIONS), 7) else AlertService.match(this)
        }.show()
    }

    override fun onRequestPermissionsResult(code: Int, p: Array<String>, r: IntArray) {
        super.onRequestPermissionsResult(code, p, r)
        if (code != 7) return
        if (AlertService.allowed(this)) { AlertService.match(this); return }
        val s = AlertSettings.load(this); AlertSettings(false, s.cpu, s.gpu, s.tests, s.battery).save(this)
        AlertDialog.Builder(this).setTitle("Alerts are off").setMessage("Android isn't letting RevoScope send notifications. Allow them in Settings > Notifications > App notifications, then turn alerts on again.").setPositiveButton("OK", null).show()
    }

    companion object { @Volatile var watchingTests = false }

    // ---- every sensor
    inner class SensorPage {
        private var all = listOf<Hw>(); private var items = listOf<Any>()
        private val find = EditText(this@MainActivity).apply { hint = "Search sensors"; setTextColor(TEXT); setHintTextColor(MUTED); textSize = 16f; background = box(PANEL, 12, LINE); setPadding(dp(16), 0, dp(16), 0); isSingleLine = true; addTextChangedListener(object : TextWatcher { override fun afterTextChanged(e: Editable?) { sift() }; override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}; override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {} }) }
        private val none = label(15f, MUTED).apply { text = "No sensor matches."; setPadding(dp(20), dp(16), dp(20), 0); visibility = View.GONE }
        private val adapter = object : BaseAdapter() {
            override fun getCount() = items.size
            override fun getItem(i: Int) = items[i]
            override fun getItemId(i: Int) = i.toLong()
            override fun getViewTypeCount() = 2
            override fun getItemViewType(i: Int) = if (items[i] is Hw) 0 else 1
            override fun isEnabled(i: Int) = (items[i] as? Reading)?.value != null
            override fun getView(i: Int, old: View?, parent: ViewGroup): View {
                val x = items[i]
                if (x is Hw) return ((old as? TextView) ?: label(15f, ACCENT, true).apply { setPadding(dp(20), dp(20), dp(20), dp(6)); if (Build.VERSION.SDK_INT >= 28) isAccessibilityHeading = true }).apply { text = x.name }
                val r = x as Reading
                val v = (old as? LinearLayout) ?: row().apply {
                    gravity = Gravity.CENTER_VERTICAL; setPadding(dp(20), dp(8), dp(20), dp(8))
                    addView(column().apply { addView(label(16f, TEXT)); addView(label(13f, MUTED).apply { fontFeatureSettings = "tnum" }) }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                    addView(label(17f, TEXT, true).apply { fontFeatureSettings = "tnum" }, LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = dp(12) })
                }
                val c = v.getChildAt(0) as LinearLayout
                (c.getChildAt(0) as TextView).text = r.label
                (c.getChildAt(1) as TextView).text = if (r.avg == null) r.type else "Min ${r.text(r.min)}   Max ${r.text(r.max)}   Avg ${r.text(r.avg)}"
                (v.getChildAt(1) as TextView).text = r.text()
                return v
            }
        }
        val view = column().apply {
            addView(find, LinearLayout.LayoutParams(MATCH_PARENT, dp(52)).apply { setMargins(dp(16), 0, dp(16), dp(4)) }); addView(none)
            addView(ListView(this@MainActivity).apply { divider = null; adapter = this@SensorPage.adapter; setOnItemClickListener { _, _, i, _ -> (items[i] as? Reading)?.let { r -> history(r, all.firstOrNull { h -> h.readings.contains(r) }?.name ?: "") } } }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        }

        fun show(l: List<Hw>) { all = l; sift() }
        private fun sift() {
            val w = find.text.toString().trim().lowercase().split(' ').filter { it.isNotEmpty() }
            items = all.flatMap { h -> val r = h.readings.filter { x -> w.all { (h.name + " " + x.label + " " + x.type).lowercase().contains(it) } }; if (r.isEmpty()) emptyList() else listOf<Any>(h) + r }
            none.visibility = if (items.isEmpty() && all.isNotEmpty()) View.VISIBLE else View.GONE
            adapter.notifyDataSetChanged()
        }
    }
}
