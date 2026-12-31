package com.itsjustrevo.revoscope

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

/** A version of this app on GitHub. */
class Release(val v: String, val url: String, val notes: String) {
    fun save() = JSONObject().put("v", v).put("url", url).put("notes", notes).toString()
    companion object { fun load(s: String) = JSONObject(s).let { Release(it.getString("v"), it.getString("url"), it.getString("notes")) } }
}

/** Looks for a newer version on GitHub and says so. The browser downloads it and Android installs it, so this app needs no right to install apps:
 *  Play Protect blocks apps that ask for that. Android itself refuses an update that isn't signed with the same key. */
object Updates {
    private const val FEED = "https://api.github.com/repos/ItsJustRevo/revoscope/releases?per_page=50"
    private const val FILES = "https://github.com/ItsJustRevo/revoscope/releases/download/"
    private const val DAY = 24 * 60 * 60 * 1000L

    private val main = Handler(Looper.getMainLooper())
    // used on the main thread only
    var busy = false; private set
    var said = ""; private set
    var seen: (() -> Unit)? = null

    private fun prefs(c: Context) = c.getSharedPreferences("updates", Context.MODE_PRIVATE)
    private fun info(c: Context) = c.packageManager.getPackageInfo(c.packageName, 0)
    fun mine(c: Context) = info(c).versionName ?: "0"
    fun daily(c: Context) = prefs(c).getBoolean("daily", true)
    fun daily(c: Context, on: Boolean) { prefs(c).edit().putBoolean("daily", on).apply(); match(c) }
    fun found(c: Context): Release? = try { prefs(c).getString("found", null)?.let { Release.load(it) }?.takeIf { newer(it.v, mine(c)) } } catch (e: Exception) { null }

    fun newer(a: String, b: String): Boolean {
        val x = a.split('.').map { it.toIntOrNull() ?: 0 }; val y = b.split('.').map { it.toIntOrNull() ?: 0 }
        for (i in 0 until maxOf(x.size, y.size)) { val d = x.getOrElse(i) { 0 } - y.getOrElse(i) { 0 }; if (d != 0) return d > 0 }
        return false
    }

    /** The newest release that has this app, or null when there's none newer than mine. */
    fun pick(json: String, mine: String): Release? {
        var best: Release? = null
        val l = JSONArray(json)
        for (i in 0 until l.length()) {
            val o = l.getJSONObject(i); val tag = o.optString("tag_name")
            if (o.optBoolean("draft") || !Regex("v\\d{1,4}\\.\\d{1,4}\\.\\d{1,4}").matches(tag)) continue
            val v = tag.substring(1); if (!newer(v, best?.v ?: mine)) continue
            val name = "RevoScope-Phone-$v.apk"; val files = o.optJSONArray("assets") ?: continue
            for (k in 0 until files.length()) {
                val f = files.getJSONObject(k)
                if (f.optString("name") != name || f.optString("browser_download_url") != "$FILES$tag/$name") continue
                best = Release(v, "$FILES$tag/$name", news(o.optString("body")))
            }
        }
        return best
    }

    /** The "What's new" part of the release notes as plain text. */
    private fun news(body: String): String {
        val t = body.replace("\r", ""); val at = t.indexOf("## What's new"); if (at < 0) return ""
        val from = t.indexOf('\n', at); if (from < 0) return ""
        val to = t.indexOf("\n## ", from).let { if (it < 0) t.length else it }
        return t.substring(from, to).replace(Regex("\\[([^\\]]*)\\]\\([^)]*\\)"), "$1").replace("**", "").replace("`", "").replace(Regex("(?m)^- "), "\u2022 ").replace(Regex("\n{3,}"), "\n\n").trim().take(6000)
    }

    private fun ask(c: Context, url: String): HttpURLConnection = (URL(url).openConnection() as HttpURLConnection).apply {
        connectTimeout = 15000; readTimeout = 20000; setRequestProperty("User-Agent", "RevoScope-Phone/" + mine(c))
        if (responseCode != 200) { disconnect(); throw IOException("answer $responseCode") }
    }

    /** Asks GitHub. Not on the main thread. */
    fun look(c: Context): Release? {
        prefs(c).edit().putLong("last", System.currentTimeMillis()).apply()
        val k = ask(c, FEED); val o = java.io.ByteArrayOutputStream()
        try { k.inputStream.use { i -> val b = ByteArray(65536); while (true) { val n = i.read(b); if (n < 0) break; o.write(b, 0, n); if (o.size() > 8 * 1024 * 1024) throw IOException("too much") } } } finally { k.disconnect() }
        val r = pick(o.toString("UTF-8"), mine(c))
        prefs(c).edit().apply { if (r == null) remove("found") else putString("found", r.save()) }.apply()
        return r
    }
    fun due(c: Context) = daily(c) && System.currentTimeMillis() - prefs(c).getLong("last", 0) !in 0 until DAY

    /** quiet: a check nobody asked for says nothing when it fails. */
    fun check(c: Context, quiet: Boolean) {
        if (busy) return
        busy = true; said = ""; seen?.invoke()
        thread {
            val t = try { if (look(c) == null && !quiet) "This is the newest version" else "" } catch (e: Exception) { if (quiet) "" else "Can't reach GitHub right now. Check that this phone is online, then try again." }
            main.post { busy = false; said = t; seen?.invoke() }
        }
    }

    /** Opens the download in the browser. Job 2 then notices when the new version is there. */
    fun get(c: Context, r: Release) {
        try { c.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(r.url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) } catch (e: Exception) { said = "This phone has no browser to download it with."; seen?.invoke(); return }
        prefs(c).edit().putLong("from", info(c).longVersionCode).putLong("at", System.currentTimeMillis()).apply()
        c.getSystemService(JobScheduler::class.java).schedule(JobInfo.Builder(2, ComponentName(c, UpdateJob::class.java)).setMinimumLatency(20000).setOverrideDeadline(30000).setBackoffCriteria(20000, JobInfo.BACKOFF_POLICY_LINEAR).build())
        said = "Open the download, then tap Update"; seen?.invoke()
    }

    // ---- once a day, also while the app is closed
    fun match(c: Context) {
        val s = c.getSystemService(JobScheduler::class.java)
        if (!daily(c)) s.cancel(1)
        else if (s.getPendingJob(1) == null) s.schedule(JobInfo.Builder(1, ComponentName(c, UpdateJob::class.java)).setPeriodic(DAY).setRequiredNetworkType(JobInfo.NETWORK_TYPE_ANY).setPersisted(true).build())
    }

    private fun note(c: Context, title: String, text: String, page: Boolean) {
        val n = c.getSystemService(NotificationManager::class.java)
        n.createNotificationChannel(NotificationChannel("updates", "App updates", NotificationManager.IMPORTANCE_DEFAULT))
        val open = PendingIntent.getActivity(c, 6, Intent(c, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP).putExtra("updates", page), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        n.notify(6, Notification.Builder(c, "updates").setSmallIcon(R.drawable.note).setColor(ACCENT).setContentTitle(title).setContentText(text).setContentIntent(open).setAutoCancel(true).build())
    }
    /** One notification for each version, and none if notifications aren't allowed. */
    fun announce(c: Context, r: Release) {
        if (prefs(c).getString("told", "") == r.v || !AlertService.allowed(c)) return
        prefs(c).edit().putString("told", r.v).apply(); note(c, "RevoScope ${r.v} is available", "Tap to see what's new and update.", true)
    }

    /** True once after an update: Android often drops the messages about it while it swaps the app, so this is asked when the app opens and by job 2. */
    @Synchronized fun arrived(c: Context): Boolean {
        val p = prefs(c); val from = p.getLong("from", 0); if (from == 0L || info(c).longVersionCode <= from) return false
        p.edit().remove("from").remove("at").remove("found").commit(); return true
    }
    fun replaced(c: Context) { if (arrived(c) && AlertService.allowed(c)) note(c, "RevoScope was updated", "You now have ${mine(c)}. Tap to open it, so alerts can start again.", false) }
    /** Job 2 looks again for half an hour, because the person has to open the download first. */
    fun waiting(c: Context) = System.currentTimeMillis() - prefs(c).getLong("at", 0) in 0 until 1800000
    fun opened(c: Context) { c.getSystemService(NotificationManager::class.java).cancel(6); if (arrived(c)) c.getSystemService(JobScheduler::class.java).cancel(2) }
}

class UpdateJob : JobService() {
    override fun onStartJob(p: JobParameters): Boolean {
        if (p.jobId == 2) { Updates.replaced(this); if (!Updates.waiting(this)) return false; jobFinished(p, true); return true }
        thread { try { if (Updates.daily(this)) Updates.look(applicationContext)?.let { Updates.announce(applicationContext, it) } } catch (e: Exception) { }; jobFinished(p, false) }
        return true
    }
    override fun onStopJob(p: JobParameters) = false
}

class UpdatePage(a: MainActivity) : Page(a, "App Updates") {
    private val state = a.label(18f, TEXT, true).apply { accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE }
    private val have = a.label(14f, MUTED).apply { setPadding(0, a.dp(4), 0, 0) }
    private val button = a.label(17f, TEXT, true).apply { gravity = Gravity.CENTER; setOnClickListener { tap() } }
    private val how = a.label(15f, TEXT).apply { text = "Your browser downloads it. Open the file, and Android asks if you want to update. Your phone stays paired.\n\nOpen RevoScope again afterwards, so alerts can start again."; setPadding(0, a.dp(12), 0, 0); setLineSpacing(0f, 1.15f) }
    private val news = a.label(15f, TEXT).apply { setPadding(0, a.dp(20), 0, 0); setLineSpacing(0f, 1.15f) }
    override val view: View = ScrollView(a).apply {
        val c = a.column().apply { setPadding(a.dp(20), a.dp(8), a.dp(20), a.dp(24)) }
        c.addView(state); c.addView(have)
        c.addView(button, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(56)).apply { topMargin = a.dp(16) })
        c.addView(how)
        c.addView(Switch(a).apply { text = "Look for updates every day"; textSize = 16f; minHeight = a.dp(48); isChecked = Updates.daily(a); setOnCheckedChangeListener { _, on -> Updates.daily(a, on) } }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = a.dp(12) })
        c.addView(a.label(14f, MUTED).apply { text = "The app asks GitHub, and nothing about your PC is sent." })
        c.addView(news)
        addView(c)
    }
    init { draw() }
    override fun show(o: JSONObject) {}

    fun draw() {
        val r = Updates.found(a); val busy = Updates.busy
        state.text = if (Updates.said != "") Updates.said else if (r != null) "RevoScope ${r.v} is available" else "RevoScope ${Updates.mine(a)}"
        have.text = "You have ${Updates.mine(a)}."; have.visibility = if (r != null || Updates.said != "") View.VISIBLE else View.GONE
        button.text = if (busy) "Checking..." else if (r != null) "Download ${r.v}" else "Check for Updates"
        val strong = !busy && r != null
        a.press(button, a.box(if (strong) ACCENT else PANEL, 12, if (strong) 0 else LINE)); button.setTextColor(if (strong) 0xFF1B1206.toInt() else TEXT); button.isEnabled = !busy; button.isClickable = !busy
        how.visibility = if (r != null) View.VISIBLE else View.GONE
        news.text = if (r != null && r.notes != "") "What's new\n\n${r.notes}" else ""
    }

    private fun tap() { val r = Updates.found(a); if (r == null) Updates.check(a.applicationContext, false) else Updates.get(a.applicationContext, r) }
}
