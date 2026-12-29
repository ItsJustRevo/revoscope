package com.itsjustrevo.revoscope

import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.Uri
import android.os.BatteryManager
import android.util.Base64
import org.json.JSONObject
import java.io.BufferedReader
import java.io.Closeable
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

/** What the QR code in RevoScope says. */
class PairCode(val host: String, val port: Int, val finger: String, val code: String) {
    companion object {
        fun parse(text: String): PairCode? {
            val u = Uri.parse(text)
            if (u.scheme != "revoscope" || u.host != "pair" || u.isOpaque) return null
            val host = u.getQueryParameter("a") ?: return null
            val port = u.getQueryParameter("p")?.toIntOrNull() ?: return null
            val finger = u.getQueryParameter("f") ?: return null
            val code = u.getQueryParameter("c") ?: return null
            return if (home(host) && port in 1..65535 && finger.length == 43) PairCode(host, port, finger, code) else null
        }

        /** Only plain addresses of a home network, never a name or an address on the internet. */
        fun home(host: String): Boolean {
            val b = host.split('.').map { it.toIntOrNull() ?: return false }
            if (b.size != 4 || b.any { it !in 0..255 }) return false
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] in 16..31 || b[0] == 169 && b[1] == 254
        }
    }
}

/** The PC this phone is paired with. Kept in the app's own storage and left out of backups. */
class Pc(val name: String, val host: String, val port: Int, val finger: String, val id: String, val key: String) {
    fun at(h: String, p: Int) = Pc(name, h, p, finger, id, key)

    fun save(c: Context) = prefs(c).edit().putString("name", name).putString("host", host).putInt("port", port)
        .putString("finger", finger).putString("id", id).putString("key", key).apply()

    companion object {
        private fun prefs(c: Context) = c.getSharedPreferences("pc", Context.MODE_PRIVATE)
        fun load(c: Context): Pc? {
            val p = prefs(c)
            return Pc(p.getString("name", null) ?: return null, p.getString("host", null) ?: return null, p.getInt("port", 0),
                p.getString("finger", null) ?: return null, p.getString("id", null) ?: return null, p.getString("key", null) ?: return null)
        }
        fun forget(c: Context) = prefs(c).edit().clear().apply()
    }
}

/** The PC answered and said no: the code is used up, or this phone was removed. */
class Refused(val why: String) : IOException(why)

/** One encrypted connection. It trusts exactly one certificate: the one from the QR code. */
class Conn(host: String, port: Int, finger: String) : Closeable {
    private val plain = Socket()
    private val tls: SSLSocket
    private val reader: BufferedReader

    init {
        try {
            plain.connect(InetSocketAddress(host, port), 3000)
            plain.soTimeout = 10000
            plain.tcpNoDelay = true
            val only = object : X509TrustManager {
                override fun getAcceptedIssuers() = arrayOf<X509Certificate>()
                override fun checkClientTrusted(c: Array<X509Certificate>, a: String) = throw CertificateException()
                override fun checkServerTrusted(c: Array<X509Certificate>, a: String) {
                    val got = Base64.encodeToString(MessageDigest.getInstance("SHA-256").digest(c[0].encoded), Base64.URL_SAFE or Base64.NO_PADDING or Base64.NO_WRAP)
                    if (got != finger) throw CertificateException("This isn't the PC the phone was paired with.")
                }
            }
            tls = SSLContext.getInstance("TLS").apply { init(null, arrayOf(only), null) }.socketFactory.createSocket(plain, host, port, true) as SSLSocket
            tls.startHandshake()
            reader = tls.inputStream.bufferedReader()
        } catch (e: Exception) { plain.close(); throw e }
    }

    fun patience(ms: Int) { plain.soTimeout = ms }

    fun ask(q: JSONObject): JSONObject {
        tls.outputStream.write((q.toString() + "\n").toByteArray())
        tls.outputStream.flush()
        val a = JSONObject(reader.readLine() ?: throw IOException("The PC hung up."))
        if (!a.optBoolean("ok")) throw Refused(a.optString("error"))
        return a
    }

    override fun close() { try { plain.close() } catch (_: IOException) { } }

    companion object {
        fun pair(q: PairCode, phone: String): Pc = Conn(q.host, q.port, q.finger).use {
            val a = it.ask(JSONObject().put("op", "pair").put("code", q.code).put("name", phone))
            Pc(a.getString("pc"), q.host, q.port, q.finger, a.getString("id"), a.getString("key"))
        }

        /** Asks the home network where the PC went. Only the right PC knows the fingerprint, and its certificate is checked again on connecting. */
        fun find(pc: Pc): Pc? {
            val say = "RevoScope? ${pc.finger.take(16)}".toByteArray()
            val to = NetworkInterface.getNetworkInterfaces().toList().filter { it.isUp && !it.isLoopback }.flatMap { it.interfaceAddresses }.mapNotNull { it.broadcast }
            DatagramSocket().use { s ->
                s.broadcast = true
                s.soTimeout = 1200
                for (a: InetAddress in to) try { s.send(DatagramPacket(say, say.size, a, pc.port)) } catch (_: IOException) { }
                val r = DatagramPacket(ByteArray(64), 64)
                try { s.receive(r) } catch (_: IOException) { return null }
                val t = String(r.data, 0, r.length)
                val host = r.address.hostAddress ?: return null
                val port = if (t.startsWith("RevoScope! ")) t.substring(11).toIntOrNull() else null
                return if (port != null && PairCode.home(host)) pc.at(host, port) else null
            }
        }
    }
}

/** This phone's own battery, for the top of RevoScope's window on the PC. Looked at every 10 seconds at most. */
object Power {
    private var at: Long? = null
    private var level = -1
    private var plugged = false
    @Synchronized fun on(c: Context, q: JSONObject): JSONObject {
        val now = System.nanoTime()
        if (at.let { it == null || now - it > 10_000_000_000L }) {
            at = now
            val i = c.applicationContext.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
            val n = i?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
            val of = i?.getIntExtra(BatteryManager.EXTRA_SCALE, 0) ?: 0
            level = if (n >= 0 && of > 0) (n * 100 / of).coerceIn(0, 100) else -1
            plugged = (i?.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) ?: 0) != 0
        }
        return if (level < 0) q else q.put("level", level).put("plugged", plugged)
    }
}

enum class PcState { CONNECTING, LIVE, LOST, REMOVED, SENSORS }

/** Reads the PC twice a second while the app is on screen, and finds its way back after a break. */
class Reader(private val c: Context, private var pc: Pc, private val tell: (PcState, Snap?) -> Unit) : Thread("pc") {
    @Volatile private var done = false
    @Volatile private var conn: Conn? = null

    /** Called with a request, and its answer or why there is none. */
    @Volatile var seen: (JSONObject, JSONObject?, String) -> Unit = { _, _, _ -> }
    @Volatile private var watch: JSONObject? = null
    private val orders = LinkedBlockingQueue<JSONObject>()
    fun order(q: JSONObject) { orders.put(q) }
    fun look(q: JSONObject?) { val was = watch?.toString(); watch = q; if (q != null && q.toString() != was) orders.put(q) }
    private fun askOne(k: Conn, q: JSONObject) { val o = try { k.ask(q) } catch (e: Refused) { seen(q, null, e.why); return }; seen(q, o, "") }

    fun finish() { done = true; interrupt(); conn?.let { x -> Thread { x.close() }.start() } }

    private fun open(): Conn {
        val k = Conn(pc.host, pc.port, pc.finger)
        conn = k
        try { k.ask(Power.on(c, JSONObject().put("op", "hello").put("id", pc.id).put("key", pc.key))) } catch (e: Exception) { k.close(); throw e }
        return k
    }

    override fun run() {
        tell(PcState.CONNECTING, null)
        while (!done) {
            try {
                val k = try { open() } catch (e: Refused) { throw e } catch (e: Exception) {
                    if (done) return
                    pc = Conn.find(pc) ?: throw e
                    open().also { pc.save(c) }
                }
                k.use {
                    orders.clear()   // a tap from before the break must not start a test now
                    var since = 0L
                    var fresh = System.nanoTime()
                    var last: Snap? = null
                    var looked = 0L
                    var next = System.nanoTime()
                    while (!done) {
                        next = maxOf(next + 500_000_000L, System.nanoTime() + 100_000_000L)   // an even beat, however long the answers take
                        try {
                            val a = k.ask(Power.on(c, JSONObject().put("op", "read").put("since", since)))
                            val d = a.optJSONObject("data")
                            if (d != null && d.optBoolean("ready")) { since = d.optLong("updated_ms"); fresh = System.nanoTime(); last = Snap.parse(d); tell(PcState.LIVE, last) }
                            else if (System.nanoTime() - fresh > 15_000_000_000L) tell(PcState.SENSORS, null)
                            else a.optJSONObject("frames")?.let { f -> last?.let { x -> tell(PcState.LIVE, Snap(x.hardware, f)) } }   // only the FPS is new
                        } catch (e: Refused) { tell(PcState.SENSORS, null) }
                        if (System.nanoTime() - looked > 1_900_000_000L) watch?.let { looked = System.nanoTime(); askOne(k, it) }
                        while (System.nanoTime() < next + 1_000_000_000L) askOne(k, orders.poll(maxOf(0L, next - System.nanoTime()), TimeUnit.NANOSECONDS) ?: break)   // all that wait, so a slider doesn't shift the beat
                    }
                }
            }
            catch (e: InterruptedException) { return }
            catch (e: Refused) { if (!done) tell(PcState.REMOVED, null); return }
            catch (e: Exception) {
                if (done) return
                tell(PcState.LOST, null)
                try { sleep(3000) } catch (_: InterruptedException) { return }
            }
        }
    }
}
