package com.itsjustrevo.revoscope

import android.animation.ValueAnimator
import android.annotation.SuppressLint
import android.graphics.Outline
import android.os.Build
import android.view.View
import android.view.ViewOutlineProvider
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout
import org.json.JSONArray
import org.json.JSONObject

/** The theme's animated picture on the Live tab: assets/scene.html, drawn from the PC's real readings. Nothing is loaded from the network. */
@SuppressLint("ViewConstructor", "SetJavaScriptEnabled")
internal class Scene(a: MainActivity) : FrameLayout(a) {
    private val web = WebView(a)
    private var ready = false
    private var last: JSONObject? = null

    init {
        web.settings.javaScriptEnabled = true
        web.settings.blockNetworkLoads = true
        web.settings.allowFileAccess = false
        web.settings.allowContentAccess = false
        web.setBackgroundColor(Looks.now.back)
        web.isVerticalScrollBarEnabled = false
        web.isHorizontalScrollBarEnabled = false
        web.isHapticFeedbackEnabled = false
        web.setOnLongClickListener { true }
        web.webViewClient = object : WebViewClient() {
            override fun onPageFinished(view: WebView, url: String) { ready = true; send() }
        }
        addView(web, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT, android.view.Gravity.CENTER_HORIZONTAL))
        web.loadUrl("file:///android_asset/scene.html")
    }

    fun show(data: JSONObject) { last = data; send() }
    private fun send() {
        val d = last ?: return
        if (!ready) return
        d.put("theme", Looks.now.key).put("motion", Build.VERSION.SDK_INT < 26 || ValueAnimator.areAnimatorsEnabled())
        web.evaluateJavascript("window.RS && RS.set($d)", null)
        contentDescription = "Live picture. CPU ${d.optInt("cpuT")} degrees, GPU ${d.optInt("gpuT")} degrees"
    }
    fun close() { removeView(web); web.destroy(); ready = false }

    /** As tall as the page has left, never taller than full width, the drawing scales to fit inside, so nothing is cut off.
     *  The page's first pass gets a small size; the second hands over the room that remains. */
    override fun onMeasure(w: Int, h: Int) {
        val width = MeasureSpec.getSize(w); val full = width * 640 / 500
        val tall = if (MeasureSpec.getMode(h) == MeasureSpec.EXACTLY) minOf(MeasureSpec.getSize(h), full) else minOf((220 * resources.displayMetrics.density).toInt(), full)
        val exact = MeasureSpec.makeMeasureSpec(tall, MeasureSpec.EXACTLY)
        super.onMeasure(w, exact)
    }
    override fun onWindowVisibilityChanged(v: Int) { super.onWindowVisibilityChanged(v); run(v == VISIBLE && isShown) }
    /** Also stops the drawing while another tab or page covers it. */
    override fun onVisibilityChanged(changed: View, v: Int) { super.onVisibilityChanged(changed, v); run(isShown) }
    @Suppress("UNNECESSARY_SAFE_CALL")   // the view system can call this before web exists
    private fun run(on: Boolean) { if (on) web?.onResume() else web?.onPause() }

    companion object {
        private val core = Regex("CPU Core #(\\d+)")
        private val maker = Regex("^(AMD|NVIDIA|Intel(\\(R\\))?)\\s+|\\(R\\)|\\(TM\\)|GeForce |Radeon |Core |\\s+\\d+-Core Processor")

        /** The PC sends one load per thread. The clock readings say how many real cores there are. With fewer cores than
         *  twice that (Intel's mix), the cores with two threads are numbered first. */
        private fun perCore(threads: List<Double>, h: Hw): List<Double> {
            val count = h.readings.filter { it.type == "Clock" && it.label.contains("Core #") && !it.label.contains("Effective") }.map { it.label }.distinct().size
            if (count == 0 || threads.size <= count || threads.size > count * 2) return threads
            val pairs = threads.size - count
            return List(count) { i -> if (i < pairs) (threads[2 * i] + threads[2 * i + 1]) / 2 else threads[pairs + i] }
        }

        /** Null when a reading the pictures need is missing. The Live tab then shows its usual dials, so nothing is made up. */
        fun data(cards: List<Card>, hardware: List<Hw>): JSONObject? {
            val cpu = cards.firstOrNull { it.title == "CPU" } ?: return null
            val gpu = cards.firstOrNull { it.title == "GPU" && !it.rows } ?: return null
            fun v(c: Card, name: String) = c.stats.firstOrNull { it.name == name }?.reading?.value
            val h = hardware.firstOrNull { it.type == "Cpu" } ?: return null
            val cores = h.readings.filter { it.type == "Load" && it.value != null }
                .mapNotNull { r -> core.find(r.label)?.let { it.groupValues[1].toInt() to r.value!! } }
                .groupBy({ it.first }, { it.second }).toSortedMap().values.map { it.average() }
                .let { perCore(it, h) }
            if (cores.size !in 2..24) return null
            val cpuT = v(cpu, "Temperature") ?: return null
            val gpuT = v(gpu, "Temperature") ?: return null
            val load = v(gpu, "Load") ?: return null
            val spot = v(gpu, "Hot spot")
            return JSONObject().put("cores", JSONArray(cores)).put("ccd", h.name.contains("AMD") && cores.size > 8 && cores.size <= 16)
                .put("cpu", h.name.replace(maker, "")).put("gpuName", gpu.about.replace(maker, ""))
                .put("cpuT", cpuT).put("gpuT", gpuT).put("gpu", load).put("hot", spot ?: JSONObject.NULL).put("watts", v(gpu, "Power") ?: JSONObject.NULL)
        }
    }
}
