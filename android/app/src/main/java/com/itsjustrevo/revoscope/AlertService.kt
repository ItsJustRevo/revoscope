package com.itsjustrevo.revoscope

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.Build
import android.os.IBinder
import org.json.JSONObject
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit

/** What the person wants to hear about. A limit of 0 is off. */
class AlertSettings(val on: Boolean, val cpu: Int, val gpu: Int, val tests: Boolean, val battery: Int) {
    fun save(c: Context) = prefs(c).edit().putBoolean("on", on).putInt("cpu", cpu).putInt("gpu", gpu).putBoolean("tests", tests).putInt("battery", battery).apply()
    companion object {
        private fun prefs(c: Context) = c.getSharedPreferences("alerts", Context.MODE_PRIVATE)
        fun load(c: Context) = prefs(c).let { AlertSettings(it.getBoolean("on", false), it.getInt("cpu", 90), it.getInt("gpu", 85), it.getBoolean("tests", true), it.getInt("battery", 20)) }
    }
}

/** Waits for the PC to report something. The PC does the watching, so this phone mostly sleeps. Works on home Wi-Fi only. */
class AlertService : Service() {
    private var worker: Worker? = null
    private val wifi = mutableSetOf<Network>()
    private val nudge = Semaphore(0)
    private val net = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(n: Network) { synchronized(wifi) { wifi += n }; nudge.release() }
        override fun onLost(n: Network) { synchronized(wifi) { wifi -= n }; worker?.drop() }
    }
    private val notes get() = getSystemService(NotificationManager::class.java)
    @Volatile private var stopping = false

    override fun onBind(i: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        notes.createNotificationChannel(NotificationChannel("watch", "Waiting for alerts", NotificationManager.IMPORTANCE_MIN).apply { setShowBadge(false) })
        notes.createNotificationChannel(NotificationChannel("heat", "Too hot", NotificationManager.IMPORTANCE_HIGH))
        notes.createNotificationChannel(NotificationChannel("battery", "Low battery", NotificationManager.IMPORTANCE_DEFAULT)); notes.createNotificationChannel(NotificationChannel("tests", "Tests", NotificationManager.IMPORTANCE_DEFAULT))
        getSystemService(ConnectivityManager::class.java).registerNetworkCallback(NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build(), net)
    }

    override fun onStartCommand(i: Intent?, flags: Int, id: Int): Int {
        stopping = false
        said = "Looking for your PC"   // so that Connected is written again after a restart
        startForeground(1, waiting(said), ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        worker?.finish()
        val pc = Pc.load(this); val s = AlertSettings.load(this)
        if (pc == null || !s.on || exited(this)) { stopForeground(STOP_FOREGROUND_REMOVE); stopSelf(); return START_NOT_STICKY }
        worker = Worker(pc, s).also { it.start() }
        return START_STICKY
    }

    override fun onDestroy() { stopping = true; worker?.finish(); worker = null; try { getSystemService(ConnectivityManager::class.java).unregisterNetworkCallback(net) } catch (_: Exception) { }; stopForeground(STOP_FOREGROUND_REMOVE); notes.cancel(1); super.onDestroy() }

    private fun open() = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE)
    private fun note(channel: String, title: String, text: String) = Notification.Builder(this, channel).setSmallIcon(R.drawable.note).setColor(ACCENT).setContentTitle(title).setContentText(text).setStyle(Notification.BigTextStyle().bigText(text)).setContentIntent(open())
    private fun waiting(t: String): Notification = note("watch", "RevoScope alerts are on", t).setOngoing(true).build()
    @Volatile private var said = ""
    private fun say(t: String) { if (!stopping && t != said) { said = t; notes.notify(1, waiting(t)) } }

    private inner class Worker(private var pc: Pc, private val s: AlertSettings) : Thread("alerts") {
        @Volatile private var done = false
        @Volatile private var conn: Conn? = null
        private var run = getSharedPreferences("alerts", MODE_PRIVATE).getString("run", "") ?: ""   // survives a restart, so a PC that goes down during a test is noticed

        fun finish() { done = true; interrupt(); drop() }
        fun drop() { conn?.let { x -> Thread { x.close() }.start() } }

        override fun run() {
            var wait = 10L
            while (!done) try {
                if (synchronized(wifi) { wifi.isEmpty() }) { say("Waits until this phone is on Wi-Fi"); nudge.drainPermits(); if (synchronized(wifi) { wifi.isEmpty() }) nudge.acquire(); wait = 10 }
                try {
                    val k = try { hello() } catch (e: Refused) { throw e } catch (e: Exception) { pc = Conn.find(pc) ?: throw e; hello().also { pc.save(this@AlertService) } }
                    k.use {
                        k.patience(90000); say("Connected to ${pc.name}"); wait = 10
                        while (!done) {
                            val a = k.ask(Power.on(this@AlertService, JSONObject().put("op", "alerts").put("cpu", s.cpu).put("gpu", s.gpu).put("battery", s.battery).put("tests", s.tests).put("run", run)))
                            val now = a.optString("run"); if (now != run) { run = now; getSharedPreferences("alerts", MODE_PRIVATE).edit().putString("run", run).apply() }
                            val l = a.getJSONArray("events"); for (i in 0 until l.length()) event(l.getJSONObject(i))
                        }
                    }
                }
                catch (e: Refused) {
                    if (e.why == "unknown") { notes.notify(5, note("tests", "Alerts stopped", "This phone isn't paired with the PC anymore.").setAutoCancel(true).build()); stopSelf(); return }
                    say("RevoScope on the PC is too old for alerts"); nudge.tryAcquire(300, TimeUnit.SECONDS)
                }
                catch (e: InterruptedException) { throw e }
                catch (e: Exception) { if (done) return; say("Can't reach the PC now, trying again later"); nudge.drainPermits(); if (nudge.tryAcquire(wait, TimeUnit.SECONDS)) wait = 10 else wait = minOf(wait * 2, 300) }
            } catch (e: InterruptedException) { return }
        }

        private fun hello(): Conn {
            val k = Conn(pc.host, pc.port, pc.finger); conn = k
            try { k.ask(Power.on(this@AlertService, JSONObject().put("op", "hello").put("id", pc.id).put("key", pc.key))) } catch (e: Exception) { k.close(); throw e }
            return k
        }

        private fun event(e: JSONObject) {
            if (done || stopping) return
            when (val kind = e.optString("kind")) {
                "cpu", "gpu" -> notes.notify(if (kind == "cpu") 2 else 3, note("heat", "${kind.uppercase()} is at ${e.optInt("value")} °C", "It has been at or above your ${e.optInt("limit")} °C limit for 10 seconds.").setAutoCancel(true).setShowWhen(true).build())
                "battery" -> notes.notify(e.optString("name"), 6, note("battery", "${e.optString("name")} is at ${e.optInt("value")} %", "Time to charge it.").setAutoCancel(true).setShowWhen(true).build())
                "test" -> {
                    if (MainActivity.watchingTests) return   // the result is already on the screen
                    val name = when (e.optString("test")) { "score" -> "Performance Score"; "speed" -> "Speed Test"; "winsat" -> "Windows Score"; else -> "Stability Test" }
                    val text = e.optString("summary").ifEmpty { "Open RevoScope to see how it went." }
                    notes.notify(4, note("tests", if (e.optBoolean("bad")) "$name found a problem" else "$name ended", text).setAutoCancel(true).setShowWhen(true).build())
                }
            }
        }
    }

    companion object {
        private fun prefs(c: Context) = c.getSharedPreferences("alerts", Context.MODE_PRIVATE)
        fun exited(c: Context) = prefs(c).getBoolean("exited", false)
        fun clearExited(c: Context) { if (exited(c)) prefs(c).edit().putBoolean("exited", false).apply() }
        /** Stops alerts for now without changing the user's saved alert settings. */
        fun stopForExit(c: Context) {
            prefs(c).edit().putBoolean("exited", true).commit()
            c.stopService(Intent(c, AlertService::class.java))
            c.getSystemService(NotificationManager::class.java).cancel(1)
        }
        fun allowed(c: Context) = Build.VERSION.SDK_INT < 33 || c.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED
        /** Starts, restarts or stops the service to match the settings. */
        fun match(c: Context) {
            val i = Intent(c, AlertService::class.java)
            if (!exited(c) && AlertSettings.load(c).on && Pc.load(c) != null && allowed(c)) c.startForegroundService(i) else c.stopService(i)
        }
    }
}

/** After the phone restarts or the app is updated. */
class AfterStart : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) { if (i.action == Intent.ACTION_BOOT_COMPLETED || i.action == Intent.ACTION_MY_PACKAGE_REPLACED) { if (i.action == Intent.ACTION_MY_PACKAGE_REPLACED) Updates.replaced(c); Updates.match(c); AlertService.match(c) } }
}
