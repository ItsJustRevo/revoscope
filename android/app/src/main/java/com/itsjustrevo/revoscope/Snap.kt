package com.itsjustrevo.revoscope

import org.json.JSONObject
import java.util.Locale

class Reading(val label: String, val type: String, val id: String, val value: Double?, val min: Double?, val max: Double?, val avg: Double?) {
    fun text(v: Double? = value): String = if (v == null) "-" else when (type) {
        "Temperature" -> f(0, v) + " °C"
        "Load", "Control", "Level", "Humidity" -> f(if (v < 10) 1 else 0, v) + " %"
        "Clock" -> if (v >= 1000) f(2, v / 1000) + " GHz" else f(0, v) + " MHz"
        "Voltage" -> f(3, v) + " V"
        "Power" -> f(if (v < 10) 1 else 0, v) + " W"
        "Frames" -> f(0, v)
        "Current" -> f(1, v) + " A"
        "Fan" -> f(0, v) + " RPM"
        "Data" -> f(1, v) + " GB"
        "SmallData" -> if (v >= 1024) f(1, v / 1024) + " GB" else f(0, v) + " MB"
        "Throughput" -> if (v >= 1048576) f(1, v / 1048576) + " MB/s" else f(0, v / 1024) + " KB/s"
        "Factor" -> f(2, v)
        "Timing" -> f(1, v) + " ns"
        else -> f(2, v)
    }
    companion object { fun f(d: Int, v: Double): String = String.format(Locale.US, "%.${d}f", v) }
}

class Hw(val name: String, val type: String, val id: String, val readings: List<Reading>, val charging: Boolean = false) {
    fun pick(type: String, vararg words: String): Reading? {
        val l = readings.filter { it.type == type && it.value != null }
        for (w in words) l.firstOrNull { it.label.contains(w) }?.let { return it }
        return null
    }
}

/** heat: 0 fine, 1 warm, 2 hot */
class Stat(val name: String, val value: String, val heat: Int = 0, val reading: Reading? = null, full: Double? = null, val charging: Boolean? = null) {   // charging: only a battery has it
    /** How full its bar is: of 100 for loads and temperatures, else of the total or the highest value seen. */
    val part: Float? = reading?.value?.let { v -> (full ?: if (reading.type == "Load" || reading.type == "Temperature" || reading.type == "Level") 100.0 else reading.max)?.takeIf { it > 0 }?.let { (v / it).toFloat().coerceIn(0f, 1f) } }
}
class Card(val title: String, val about: String, val stats: List<Stat>, val rows: Boolean = false)

class Snap(val hardware: List<Hw>, private val frames: JSONObject?) {
    private fun heat(r: Reading?, warm: Int, hot: Int): Int { val v = r?.value ?: return 0; return if (v >= hot) 2 else if (v >= warm) 1 else 0 }
    private fun MutableList<Stat>.put(name: String, r: Reading?, heat: Int = 0, full: Double? = null) { if (r != null) add(Stat(name, r.text(), heat, r, full)) }

    fun find(id: String): Reading? {
        if (id == "fps") return frames?.takeIf { !it.isNull("fps") }?.let { Reading("FPS", "Frames", "fps", it.optDouble("fps"), null, null, null) }
        for (h in hardware) h.readings.firstOrNull { it.id == id }?.let { return it }
        return null
    }

    /** The same picks as the PC's Dashboard. */
    fun cards(): List<Card> {
        val out = mutableListOf<Card>()
        frames?.let { q ->
            fun n(k: String) = if (q.isNull(k)) null else q.optDouble(k).takeIf { !it.isNaN() }
            n("fps")?.let { fps ->
                val s = mutableListOf(Stat("FPS", Reading.f(0, fps), 0, Reading("FPS", "Frames", "fps", fps, null, null, null)))
                n("low")?.let { s += Stat("1% low", Reading.f(0, it)) }
                n("ms")?.let { s += Stat("Frame time", Reading.f(1, it) + " ms") }
                n("lag")?.let { s += Stat("Frame to screen", Reading.f(1, it) + " ms") }
                out += Card("Game", "", s)
            } ?: run {
                if (q.optBoolean("blocked")) out += Card("Game", "", listOf(Stat("FPS", "Blocked by Radeon"), Stat("To fix it", "Live page on the PC")), true)
            }
        }
        val wireless = hardware.filter { it.type == "Battery" }.mapNotNull { h -> h.readings.firstOrNull()?.let { r -> val v = r.value; Stat(h.name, if (v == null) "Off or asleep" else r.text(), if (v == null || h.charging) 0 else if (v <= 10) 2 else if (v <= 20) 1 else 0, r, null, h.charging) } }
        if (wireless.isNotEmpty()) out += Card("Wireless", "", wireless, true)
        hardware.firstOrNull { it.type == "Cpu" }?.let { h ->
            val t = h.pick("Temperature", "Tctl", "Package", "Core Max", "Core")
            val top = h.readings.filter { it.type == "Clock" && it.label.contains("Core #") && !it.label.contains("Effective") && it.value != null }.maxByOrNull { it.value!! }
            out += Card("CPU", h.name, buildList { put("Temperature", t, heat(t, 85, 95)); put("Load", h.pick("Load", "CPU Total")); put("Power", h.pick("Power", "Package")); put("Top clock", top) })
        }
        val builtRe = Regex("Intel(?!.*Arc\\(TM\\) [AB]\\d)|Radeon(\\(TM\\))? (\\d{3}M? )?Graphics|Radeon(\\(TM\\))? \\d{3}M|Vega \\d+ Graphics|Qualcomm|Adreno", RegexOption.IGNORE_CASE)
        val gpus = hardware.filter { it.type.startsWith("Gpu") }.sortedWith(compareBy<Hw> { if (builtRe.containsMatchIn(it.name)) 1 else 0 }.thenByDescending { it.pick("SmallData", "GPU Memory Total")?.value ?: 0.0 })
        gpus.firstOrNull()?.let { h ->
            val t = h.pick("Temperature", "GPU Core", "GPU"); val spot = h.pick("Temperature", "Hot Spot")
            out += Card("GPU", h.name, buildList {
                put("Temperature", t, heat(t, 80, 90)); put("Load", h.pick("Load", "GPU Core", "D3D 3D")); put("Power", h.pick("Power", "Package", "GPU Core"))
                put("Clock", h.pick("Clock", "GPU Core")); put("Hot spot", spot, heat(spot, 95, 105)); put("Memory used", h.pick("SmallData", "GPU Memory Used", "Dedicated Memory Used", "D3D Dedicated Memory Used"), 0, h.pick("SmallData", "GPU Memory Total", "D3D Dedicated Memory Total")?.value)
            })
        }
        gpus.drop(1).forEachIndexed { idx, h ->
            val isIgpu = builtRe.containsMatchIn(h.name)
            val t = h.pick("Temperature", "GPU Core", "GPU VR SoC", "GPU")
            val load = if (isIgpu) h.pick("Load", "D3D 3D", "GPU Core") else h.pick("Load", "GPU Core", "D3D 3D")
            val total = h.pick("SmallData", "GPU Memory Total", "D3D Dedicated Memory Total")?.value
            out += Card(if (isIgpu) "Integrated GPU" else "GPU ${idx + 2}", h.name, buildList {
                put("Load", load); put("Temperature", t, heat(t, 80, 90)); put("Power", h.pick("Power", "GPU Core", "Package", "GPU"))
                put("Clock", h.pick("Clock", "GPU Core")); put("Memory used", h.pick("SmallData", "GPU Memory Used", "Dedicated Memory Used", "D3D Dedicated Memory Used"), 0, total)
            }, true)
        }
        hardware.firstOrNull { it.id == "/ram" }?.let { h ->
            val used = h.pick("Data", "Used"); val free = h.pick("Data", "Available")
            val stick = hardware.filter { it.id.startsWith("/memory/dimm") }.mapNotNull { it.pick("Temperature", "DIMM") }.maxByOrNull { it.value!! }
            val total = if (used != null && free != null) Reading.f(0, used.value!! + free.value!!) + " GB" else ""
            out += Card("Memory", total, buildList { put("In use", h.pick("Load", "Memory")); put("Used", used, 0, free?.value?.let { f -> used?.value?.plus(f) }); put("Hottest stick", stick, heat(stick, 70, 85)) })
        }
        val drives = hardware.filter { it.type == "Storage" }.mapNotNull { h -> h.readings.firstOrNull { it.type == "Temperature" && it.value != null && !it.label.contains("Warning") && !it.label.contains("Critical") }?.let { Stat(h.name, it.text(), heat(it, 65, 75), it) } }
        if (drives.isNotEmpty()) out += Card("Drives", "", drives, true)
        val fans = hardware.flatMap { h -> h.readings.filter { it.type == "Fan" && (it.value ?: 0.0) > 0 } }.map { Stat(it.label, it.text(), 0, it) }
        if (fans.isNotEmpty()) out += Card("Fans", "", fans, true)
        return out.filter { it.stats.isNotEmpty() }
    }

    companion object {
        fun parse(o: JSONObject): Snap {
            fun num(x: JSONObject, k: String) = if (x.isNull(k)) null else x.optDouble(k).takeIf { !it.isNaN() }
            val hw = o.getJSONArray("hardware")
            return Snap(List(hw.length()) { i ->
                val h = hw.getJSONObject(i); val rs = h.getJSONArray("readings")
                Hw(h.getString("name").trim(), h.getString("type"), h.getString("id"), List(rs.length()) { j ->
                    val r = rs.getJSONObject(j)
                    Reading(r.getString("label"), r.getString("type"), r.getString("id"), num(r, "value"), num(r, "min"), num(r, "max"), num(r, "avg"))
                }, h.optBoolean("charging"))
            }, o.optJSONObject("frames"))
        }
    }
}
