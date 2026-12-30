package com.itsjustrevo.revoscope

import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Typeface
import android.os.SystemClock
import android.text.TextPaint
import android.text.TextUtils
import android.transition.AutoTransition
import android.transition.TransitionManager
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.animation.LinearInterpolator
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import kotlin.math.abs
import kotlin.math.min

/** The Live page: FPS while a game runs, CPU and GPU temperature dials, a tile for each other reading, then drives and fans.
 *  The views stay while the same things are shown, only what they show changes. */
class LivePage(private val a: MainActivity) {
    private class Cell(val about: String, val stat: Stat)
    private val list = a.column().apply { setPadding(a.dp(16), a.dp(4), a.dp(16), a.dp(16)) }
    val view = ScrollView(a).apply { addView(list) }
    private val wide = a.wide()   // sideways: everything on top in one slim row
    private var shape = ""
    private var cells = listOf<Cell>()
    private val slots = mutableListOf<(Stat) -> Unit>()

    private fun title(name: String, heat: Int) = name + when (heat) { 2 -> " (hot)"; 1 -> " (warm)"; else -> "" }
    private fun color(heat: Int) = when (heat) { 2 -> HOT; 1 -> ACCENT; else -> TEXT }
    private fun TextView.put(t: String) { if (text.toString() != t) text = t }
    private fun number(size: Float, color: Int = TEXT) = a.label(size, color, true).apply { fontFeatureSettings = "tnum"; maxLines = 1 }
    private fun quiet(size: Float, t: String = "") = a.label(size, MUTED).apply { text = t; maxLines = 1; ellipsize = TextUtils.TruncateAt.END }
    private fun tap(v: View, i: Int, radius: Int, line: Int = LINE, back: Int = PANEL) { a.press(v, a.box(back, radius, line)); v.setOnClickListener { cells.getOrNull(i)?.let { a.history(it.stat.reading, it.about) } } }
    private fun add(v: View) { list.addView(v, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { bottomMargin = a.dp(8) }) }
    private fun line(l: List<View>, lead: Float = 1f) { if (l.isNotEmpty()) add(a.row().apply { l.forEachIndexed { i, v -> addView(v, LinearLayout.LayoutParams(0, MATCH_PARENT, if (i == 0) lead else 1f).apply { if (i > 0) marginStart = a.dp(8) }) } }) }

    fun show(cards: List<Card>) {
        fun of(l: List<Card>) = l.flatMap { c -> c.stats.map { c to it } }
        val game = cards.firstOrNull { it.title == "Game" && !it.rows }
        val (first, last) = cards.filter { it.rows }.partition { it.title == "Game" }
        val (dials, rest) = of(cards.filter { !it.rows && it !== game }).partition { it.second.name == "Temperature" }
        val tiles = rest.sortedBy { when (it.second.name) { "Load" -> 0; "Power" -> 1; "Clock", "Top clock" -> 2; else -> 3 } }   // CPU next to GPU
        val all = of(first) + of(listOfNotNull(game)) + dials + tiles + of(last)
        cells = all.map { (c, s) -> Cell(if (c.about == "" || c.title == "Memory") c.title else c.about, s) }
        val s = all.joinToString("|") { (c, s) -> c.title + c.about + c.rows + s.name + (s.reading != null) }
        if (s != shape) {
            if (shape != "" && view.isShown) TransitionManager.beginDelayedTransition(list, AutoTransition().setDuration(200))
            shape = s; list.removeAllViews(); slots.clear()
            first.forEach { add(rows(it)) }
            val fps = game?.let { hero(it) }
            val round = dials.map { (c, _) -> dial(c, wide || game != null) }
            if (wide) line(listOfNotNull(fps) + round, if (fps != null) 2.7f else 1f) else { fps?.let { add(it) }; line(round) }
            tiles.map { (c, x) -> tile(when (x.name) { "Hottest stick" -> "Hottest memory stick"; "Top clock" -> "CPU clock"; "Memory used" -> "GPU memory"; else -> c.title + " " + x.name.lowercase() }) }.chunked(if (wide) 4 else 2).forEach { line(it) }
            val end = last.map { rows(it) }; if (wide) line(end) else end.forEach { add(it) }
        }
        all.forEachIndexed { i, x -> slots[i](x.second) }
    }

    private fun hero(c: Card): View {
        val box = (if (wide) a.row() else a.column()).apply { gravity = Gravity.CENTER_VERTICAL; setPadding(a.dp(20), a.dp(8), a.dp(12), a.dp(10)) }
        tap(box, slots.size, 20, ACCENT)
        val n = number(if (wide) 48f else 64f, ACCENT).apply { includeFontPadding = false }
        box.addView(a.row().apply { addView(n); addView(quiet(18f, "FPS").apply { setPadding(a.dp(8), 0, 0, 0) }) })
        val glide = Glide(steady = true) { n.put(Math.round(it).toString()) }
        slots += { s -> s.reading?.value?.let { glide.to(it.toFloat()) } }
        if (c.stats.size > 1) box.addView(a.row().apply {
            if (wide) setPadding(a.dp(18), 0, 0, 0) else setPadding(0, a.dp(4), 0, 0)
            c.stats.drop(1).forEach { s ->
                val v = number(18f)
                addView(a.column().apply { addView(v); addView(quiet(13f, s.name)) }, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
                slots += { x -> v.put(x.value) }
            }
        }, LinearLayout.LayoutParams(if (wide) 0 else MATCH_PARENT, WRAP_CONTENT, if (wide) 1f else 0f))
        return box
    }

    private fun dial(c: Card, small: Boolean): View {
        val d = Dial(a, small, c.about); tap(d, slots.size, 20)
        slots += { s -> d.show(s.reading?.value ?: 0.0, title(c.title, s.heat), if (s.heat == 2) HOT else ACCENT, color(s.heat)) }
        return d
    }

    private fun tile(name: String): View {
        val n = quiet(13f); val v = number(17f); val b = Bar(a)
        val box = a.column().apply { gravity = Gravity.CENTER_VERTICAL; minimumHeight = a.dp(48); setPadding(a.dp(12), a.dp(8), a.dp(12), a.dp(10)); addView(a.row().apply { gravity = Gravity.CENTER_VERTICAL; addView(n, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)); addView(v) }); addView(b, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(3)).apply { topMargin = a.dp(6) }) }
        tap(box, slots.size, 14)
        slots += { s -> n.put(title(name, s.heat)); v.put(s.value); v.setTextColor(color(s.heat)); b.show(s.part, if (s.heat == 2) HOT else ACCENT) }
        return box
    }

    private fun rows(c: Card): View {
        val box = a.column().apply { background = a.box(PANEL, 16, LINE); setPadding(a.dp(16), a.dp(14), a.dp(16), a.dp(14)) }
        box.addView(a.label(17f, TEXT, true).apply { text = c.title })
        if (c.about != "") box.addView(quiet(13f, c.about).apply { setPadding(0, a.dp(2), 0, a.dp(4)) })
        c.stats.forEach { s ->
            val n = quiet(15f); val v = number(16f); val cell = if (s.charging != null) Cell2(a) else null
            box.addView(a.row().apply { minimumHeight = a.dp(40); gravity = Gravity.CENTER_VERTICAL; addView(n, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)); cell?.let { addView(it, LinearLayout.LayoutParams(a.dp(30), a.dp(18)).apply { marginEnd = a.dp(8) }) }; addView(v); if (s.reading != null) tap(this, slots.size, 8, 0, 0) })
            slots += { x -> n.put(title(x.name, x.heat)); v.put(x.value); v.setTextColor(color(x.heat)); cell?.show(x.reading?.value, x.charging == true, x.heat) }
        }
        return box
    }
}

/** Moves a shown number to its new value in 0.3 seconds, 30 steps a second and only for changes of at least [step], to save battery. Jumps when animations are off on the phone.
 *  steady: takes as long as the values are apart, at one speed, so the number never races and then waits. For FPS, 4 even steps a second. */
class Glide(private val step: Float = 0.5f, private val steady: Boolean = false, private val set: (Float) -> Unit) {
    private var now = Float.NaN
    private var goal = Float.NaN
    private var run: ValueAnimator? = null
    private var came = 0L
    private var drawn = 0L   // kept from one value to the next, so the steps stay even
    fun to(v: Float) {
        val at = SystemClock.elapsedRealtime(); val gap = at - came; came = at
        if (abs(v - goal) < step) return
        run?.cancel(); goal = v
        if (now.isNaN()) { now = v; set(v); return }
        run = ValueAnimator.ofFloat(now, v).apply { duration = if (steady) gap.coerceIn(300, 1200) + 60 else 300; if (steady) interpolator = LinearInterpolator(); val rest = if (steady) 240 else 30; addUpdateListener { now = it.animatedValue as Float; val t = SystemClock.elapsedRealtime(); if (t - drawn >= rest || it.animatedFraction >= 1f) { drawn = t; set(now) } }; start() }
    }
}

@SuppressLint("ViewConstructor")
class Bar(c: Context) : View(c) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private var part = 0f
    private var color = ACCENT
    private val glide = Glide(0.01f) { part = it; invalidate() }
    fun show(v: Float?, c: Int) { visibility = if (v == null) INVISIBLE else VISIBLE; if (c != color) { color = c; invalidate() }; if (v != null) glide.to(v) }
    override fun onDraw(g: Canvas) {
        val h = height.toFloat(); p.color = LINE; g.drawRoundRect(0f, 0f, width.toFloat(), h, h / 2, h / 2, p)
        if (part > 0.005f) { p.color = color; g.drawRoundRect(0f, 0f, maxOf(h, width * part), h, h / 2, h / 2, p) }
    }
}

/** A battery that shows how full it is. While it charges, it fills up again and again. It only moves while it's on the screen, 20 steps a second. */
@SuppressLint("ViewConstructor")
class Cell2(c: Context) : View(c) {
    private val one = c.resources.displayMetrics.density
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private val bolt = Path()
    private var level: Double? = null
    private var charging = false
    private var color = ACCENT
    fun show(v: Double?, on: Boolean, heat: Int) {
        val c = if (heat > 0) HOT else ACCENT; visibility = if (v == null) GONE else VISIBLE
        if (v != level || on != charging || c != color) { level = v; charging = on; color = c; contentDescription = if (on) "Charging" else "Battery"; invalidate() }
    }
    override fun onDraw(g: Canvas) {
        val part = ((level ?: return) / 100).toFloat().coerceIn(0.06f, 1f); val w = 25 * one; val h = 13 * one; val y = (height - h) / 2; val x = one; val full = w - 5 * one; val edge = if (charging) color else MUTED
        p.color = edge; p.style = Paint.Style.STROKE; p.strokeWidth = 1.4f * one; g.drawRoundRect(x, y, x + w, y + h, 3 * one, 3 * one, p)
        p.style = Paint.Style.FILL; g.drawRect(x + w + 1.2f * one, y + h / 2 - 2.2f * one, x + w + 3 * one, y + h / 2 + 2.2f * one, p)
        val l = x + 2.5f * one; val t = y + 2.5f * one; val b = y + h - 2.5f * one; val moves = charging && part < 1f && ValueAnimator.areAnimatorsEnabled(); p.color = color; if (moves) p.alpha = 120; g.drawRect(l, t, l + full * part, b, p); if (!charging) return
        // two seconds: fill, stay, fade back to the level
        if (moves) { val s = (SystemClock.uptimeMillis() % 2000) / 2000f; val f = min(1f, s / 0.65f); p.alpha = if (s < 0.75f) 255 else (255 * (1 - s) / 0.25f).toInt(); g.drawRect(l, t, l + full * (1 - (1 - f) * (1 - f)), b, p); postInvalidateDelayed(50) }
        bolt.rewind(); floatArrayOf(14.6f, -1.8f, 7.8f, 7.4f, 11.8f, 7.4f, 10.2f, 14.8f, 17f, 5.6f, 13f, 5.6f).toList().chunked(2).forEachIndexed { i, q -> if (i == 0) bolt.moveTo(x + q[0] * one, y + q[1] * one) else bolt.lineTo(x + q[0] * one, y + q[1] * one) }; bolt.close()
        p.color = PANEL; p.style = Paint.Style.STROKE; p.strokeWidth = 2.6f * one; p.strokeJoin = Paint.Join.ROUND; g.drawPath(bolt, p); p.style = Paint.Style.FILL; p.color = TEXT; g.drawPath(bolt, p)
    }
}

/** A temperature on a ring from 0 to 100 degrees. Small puts the number beside the ring. */
@SuppressLint("ViewConstructor")
class Dial(a: MainActivity, private val small: Boolean, private val about: String) : View(a) {
    private val one = a.resources.displayMetrics.density
    private fun sp(n: Float) = TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_SP, n, resources.displayMetrics)
    private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND; strokeWidth = (if (small) 6 else 9) * one }
    private val words = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL) }
    private val area = RectF()
    private var temp = 0f
    private var name = ""
    private var color = ACCENT
    private var ink = TEXT
    private val glide = Glide { temp = it; invalidate() }

    fun show(v: Double, n: String, c: Int, t: Int) {
        if (n != name || c != color || t != ink) { name = n; color = c; ink = t; invalidate() }
        val d = "$n ${Math.round(v)} \u00B0C"; if (contentDescription != d) contentDescription = d
        glide.to(v.toFloat())
    }
    override fun onMeasure(w: Int, h: Int) = setMeasuredDimension(MeasureSpec.getSize(w), ((if (small) 76 else 148) * one).toInt())
    private fun write(g: Canvas, t: String, x: Float, y: Float, size: Float, c: Int, room: Float) {
        words.textSize = size; val w = words.measureText(t); if (w > room) words.textSize = size * room / w
        words.color = c; g.drawText(t, x, y, words)
    }
    override fun onDraw(g: Canvas) {
        val size = if (small) 52 * one else min(106 * one, width - 32 * one)
        if (small) area.set(16 * one, (height - size) / 2, 16 * one + size, (height + size) / 2) else area.set((width - size) / 2, 14 * one, (width + size) / 2, 14 * one + size)
        ring.color = LINE; g.drawArc(area, 135f, 270f, false, ring)
        ring.color = color; if (temp > 0.5f) g.drawArc(area, 135f, 270f * (temp / 100f).coerceIn(0f, 1f), false, ring)
        val t = "${Math.round(temp)}\u00B0"
        if (small) {
            words.textAlign = Paint.Align.LEFT; val x = area.right + 12 * one; val room = width - x - 10 * one
            write(g, t, x, height / 2f + 3 * one, sp(26f), ink, room); write(g, name, x, height / 2f + 21 * one, sp(13f), MUTED, room)
        } else {
            words.textAlign = Paint.Align.CENTER; val x = width / 2f; val room = width - 20 * one; val big = min(sp(34f), 42 * one)
            words.textSize = big; val lean = words.measureText("\u00B0") / 2   // the degree sign hangs beside the centered number
            write(g, t, x + lean, area.centerY() + big * 0.36f, big, ink, size - 20 * one)
            write(g, name, x, 117 * one, sp(15f), TEXT, room)
            words.textSize = sp(12f); write(g, TextUtils.ellipsize(about, words, room, TextUtils.TruncateAt.END).toString(), x, 137 * one, sp(12f), MUTED, room)
        }
    }
}
