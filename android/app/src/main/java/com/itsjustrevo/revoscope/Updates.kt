package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageInstaller
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest
import kotlin.concurrent.thread

/** A version of this app on GitHub. */
class Release(val v: String, val url: String, val sha: String, val size: Long, val notes: String) {
    fun save() = JSONObject().put("v", v).put("url", url).put("sha", sha).put("size", size).put("notes", notes).toString()
    companion object { fun load(s: String) = JSONObject(s).let { Release(it.getString("v"), it.getString("url"), it.getString("sha"), it.getLong("size"), it.getString("notes")) } }
}

/** Looks for a newer version on GitHub, downloads it and hands it to Android, which asks before it installs anything.
 *  A download is used only if its SHA-256 is the one GitHub lists, and it's this app, newer, and signed with the same key. */
object Updates {
    private const val FEED = "https://api.github.com/repos/ItsJustRevo/revoscope/releases?per_page=10"
    private const val FILES = "https://github.com/ItsJustRevo/revoscope/releases/download/"
    private const val DAY = 24 * 60 * 60 * 1000L
    private const val MOST = 100L * 1024 * 1024
    private class Wrong(m: String) : Exception(m)

    private val main = Handler(Looper.getMainLooper())
    // used on the main thread only
    var doing = ""; private set          // "check", "load", "install" or nothing
    var part = 0; private set
    var said = ""; private set
    var seen: (() -> Unit)? = null

    private fun prefs(c: Context) = c.getSharedPreferences("updates", Context.MODE_PRIVATE)
    private fun file(c: Context) = File(c.cacheDir, "update.apk")
    private fun info(c: Context) = c.packageManager.getPackageInfo(c.packageName, 0)
    fun mine(c: Context) = info(c).versionName ?: "0"
    fun daily(c: Context) = prefs(c).getBoolean("daily", true)
    fun daily(c: Context, on: Boolean) { prefs(c).edit().putBoolean("daily", on).apply(); match(c) }
    fun found(c: Context): Release? = try { prefs(c).getString("found", null)?.let { Release.load(it) }?.takeIf { newer(it.v, mine(c)) } } catch (e: Exception) { null }
    fun ready(c: Context) = found(c)?.let { file(c).length() == it.size } ?: false

    fun newer(a: String, b: String): Boolean {
        val x = a.split('.').map { it.toIntOrNull() ?: 0 }; val y = b.split('.').map { it.toIntOrNull() ?: 0 }
        for (i in 0 until maxOf(x.size, y.size)) { val d = x.getOrElse(i) { 0 } - y.getOrElse(i) { 0 }; if (d != 0) return d > 0 }
        return false
    }

    /** The newest release that has this app with a published SHA-256, or null when there's none newer than mine. */
    fun pick(json: String, mine: String): Release? {
        var best: Release? = null
        val l = JSONArray(json)
        for (i in 0 until l.length()) {
            val o = l.getJSONObject(i); val tag = o.optString("tag_name")
            if (o.optBoolean("draft") || !Regex("v\\d{1,4}\\.\\d{1,4}\\.\\d{1,4}").matches(tag)) continue
            val v = tag.substring(1); if (!newer(v, best?.v ?: mine)) continue
            val name = "RevoScope-Phone-$v.apk"; val files = o.optJSONArray("assets") ?: continue
            for (k in 0 until files.length()) {
                val f = files.getJSONObject(k); val sha = f.optString("digest"); val size = f.optLong("size")
                if (f.optString("name") != name || f.optString("browser_download_url") != "$FILES$tag/$name" || !Regex("sha256:[0-9a-f]{64}").matches(sha) || size !in 1..MOST) continue
                best = Release(v, "$FILES$tag/$name", sha.substring(7), size, news(o.optString("body")))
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
    private fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
    private fun copy(i: InputStream, most: Long, take: (ByteArray, Int, Long) -> Unit): Long {
        val b = ByteArray(65536); var n = 0L
        while (true) { val k = i.read(b); if (k < 0) return n; n += k; if (n > most) throw Wrong("The download is bigger than GitHub says, so it was thrown away."); take(b, k, n) }
    }

    /** Asks GitHub. Not on the main thread. */
    fun look(c: Context): Release? {
        prefs(c).edit().putLong("last", System.currentTimeMillis()).apply()
        val o = java.io.ByteArrayOutputStream(); val k = ask(c, FEED)
        try { k.inputStream.use { copy(it, 8L * 1024 * 1024) { b, n, _ -> o.write(b, 0, n) } } } finally { k.disconnect() }
        val r = pick(o.toString("UTF-8"), mine(c))
        prefs(c).edit().apply { if (r == null) remove("found") else putString("found", r.save()) }.apply()
        return r
    }
    fun due(c: Context) = daily(c) && System.currentTimeMillis() - prefs(c).getLong("last", 0) !in 0 until DAY

    private fun work(c: Context, what: String, job: () -> String) {
        if (doing != "") return
        doing = what; part = 0; said = ""; seen?.invoke()
        thread {
            val t = try { job() } catch (e: Wrong) { file(c).delete(); e.message ?: "" }
                catch (e: Exception) { if (what == "install") "Android couldn't start the update. Try again." else "Can't reach GitHub right now. Check that this phone is online, then try again." }
            main.post { doing = ""; said = t; seen?.invoke() }
        }
    }

    /** quiet: a check nobody asked for says nothing when it fails. */
    fun check(c: Context, quiet: Boolean) = work(c, "check") { try { if (look(c) == null && !quiet) "This is the newest version" else "" } catch (e: Exception) { if (quiet) "" else throw e } }

    fun load(c: Context, then: () -> Unit) {
        work(c, "load") {
            val r = look(c) ?: throw Wrong("This is the newest version")   // asked again, so a version that was pulled or replaced isn't used
            val f = file(c); f.delete(); val k = ask(c, r.url)
            try { f.outputStream().use { o -> k.inputStream.use { i -> copy(i, r.size) { b, n, all -> o.write(b, 0, n); val p = (all * 100 / r.size).toInt(); main.post { if (doing == "load" && p != part) { part = p; seen?.invoke() } } } } } }
            catch (e: Exception) { f.delete(); throw e } finally { k.disconnect() }
            test(c, r)
            main.post { main.post(then) }   // after the line that says the download has ended
            ""
        }
    }

    private fun signers(p: PackageInfo) = p.signingInfo?.apkContentsSigners?.map { hex(MessageDigest.getInstance("SHA-256").digest(it.toByteArray())) }?.toSet()

    private fun test(c: Context, r: Release) {
        val f = file(c); val h = MessageDigest.getInstance("SHA-256"); f.inputStream().use { copy(it, r.size) { b, n, _ -> h.update(b, 0, n) } }
        if (hex(h.digest()) != r.sha) throw Wrong("The download isn't the file GitHub lists, so it was thrown away. Try again.")
        val m = c.packageManager; val p = m.getPackageArchiveInfo(f.path, PackageManager.GET_SIGNING_CERTIFICATES)
        if (p == null || p.packageName != c.packageName || p.longVersionCode <= info(c).longVersionCode) throw Wrong("The download isn't a newer RevoScope, so it was thrown away.")
        val s = signers(p)   // some phones can't read this from a file. Android itself checks it again when it installs
        if (s != null && s != signers(m.getPackageInfo(c.packageName, PackageManager.GET_SIGNING_CERTIFICATES))) throw Wrong("The download isn't signed with RevoScope's key, so it was thrown away.")
    }

    // ---- install. "go" remembers a tap on Update while Android's settings are open, because some phones close the app when the switch changes
    fun go(c: Context) = prefs(c).getBoolean("go", false)
    fun go(c: Context, on: Boolean) = prefs(c).edit().putBoolean("go", on).apply()

    fun install(c: Context) {
        val r = found(c) ?: return; go(c, false)
        work(c, "install") {
            test(c, r)
            val i = c.packageManager.packageInstaller; i.mySessions.forEach { try { i.abandonSession(it.sessionId) } catch (e: Exception) { } }
            val id = i.createSession(PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply { setAppPackageName(c.packageName); setSize(r.size) })
            i.openSession(id).use { s ->
                s.openWrite("app", 0, r.size).use { o -> file(c).inputStream().use { it.copyTo(o) }; s.fsync(o) }
                prefs(c).edit().putString("going", r.v).commit()
                s.commit(PendingIntent.getBroadcast(c, id, Intent(c, InstallAnswer::class.java), PendingIntent.FLAG_UPDATE_CURRENT or if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0).intentSender)
            }
            ""
        }
    }
    internal fun tell(t: String) { main.post { said = t; seen?.invoke() } }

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

    fun replaced(c: Context) {
        val p = prefs(c); file(c).delete()
        if (p.getString("going", "") == mine(c) && AlertService.allowed(c)) note(c, "RevoScope was updated", "You now have ${mine(c)}. Tap to open it.", false)
        p.edit().remove("going").remove("go").apply()
    }
}

class UpdateJob : JobService() {
    override fun onStartJob(p: JobParameters): Boolean {
        thread { try { if (Updates.daily(this)) Updates.look(applicationContext)?.let { Updates.announce(applicationContext, it) } } catch (e: Exception) { }; jobFinished(p, false) }
        return true
    }
    override fun onStopJob(p: JobParameters) = false
}

/** What Android says about the install. Only this app and Android can reach it. */
class InstallAnswer : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) {
        when (i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
            PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                val ask = if (Build.VERSION.SDK_INT >= 33) i.getParcelableExtra(Intent.EXTRA_INTENT, Intent::class.java) else @Suppress("DEPRECATION") i.getParcelableExtra(Intent.EXTRA_INTENT)
                if (ask != null) c.startActivity(ask.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            }
            PackageInstaller.STATUS_SUCCESS -> { }
            PackageInstaller.STATUS_FAILURE_ABORTED -> Updates.tell("The update wasn't installed. Tap Install when you're ready.")
            PackageInstaller.STATUS_FAILURE_STORAGE -> Updates.tell("There isn't enough free space on this phone.")
            else -> Updates.tell("Android didn't install the update. " + (i.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE) ?: ""))
        }
    }
}

class UpdatePage(a: MainActivity) : Page(a, "App Updates") {
    private val state = a.label(18f, TEXT, true).apply { accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE }
    private val have = a.label(14f, MUTED).apply { setPadding(0, a.dp(4), 0, 0) }
    private val button = a.label(17f, TEXT, true).apply { gravity = Gravity.CENTER; setOnClickListener { tap() } }
    private val news = a.label(15f, TEXT).apply { setPadding(0, a.dp(20), 0, 0); setLineSpacing(0f, 1.15f) }
    override val view: View = ScrollView(a).apply {
        val c = a.column().apply { setPadding(a.dp(20), a.dp(8), a.dp(20), a.dp(24)) }
        c.addView(state); c.addView(have)
        c.addView(button, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(56)).apply { topMargin = a.dp(16) })
        c.addView(Switch(a).apply { text = "Look for updates every day"; textSize = 16f; minHeight = a.dp(48); isChecked = Updates.daily(a); setOnCheckedChangeListener { _, on -> Updates.daily(a, on) } }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = a.dp(12) })
        c.addView(a.label(14f, MUTED).apply { text = "The app asks GitHub, and nothing about your PC is sent. Your pairing stays when you update." })
        c.addView(news)
        addView(c)
    }
    init { draw() }
    override fun show(o: JSONObject) {}

    fun draw() {
        val r = Updates.found(a); val doing = Updates.doing; val ready = Updates.ready(a)
        state.text = if (Updates.said != "") Updates.said else if (r != null) "RevoScope ${r.v} is available" else "RevoScope ${Updates.mine(a)}"
        have.text = "You have ${Updates.mine(a)}."; have.visibility = if (r != null || Updates.said != "") View.VISIBLE else View.GONE
        button.text = when { doing == "check" -> "Checking..."; doing == "load" -> "Downloading ${Updates.part} %"; doing == "install" -> "Preparing..."; ready -> "Install"; r != null -> "Update"; else -> "Check for Updates" }
        val strong = doing == "" && r != null
        a.press(button, a.box(if (strong) ACCENT else PANEL, 12, if (strong) 0 else LINE)); button.setTextColor(if (strong) 0xFF1B1206.toInt() else TEXT); button.isEnabled = doing == ""; button.isClickable = doing == ""
        news.text = if (r != null && r.notes != "") "What's new\n\n${r.notes}" else ""
    }

    private fun tap() {
        if (Updates.found(a) == null) Updates.check(a.applicationContext, false)
        else if (Updates.ready(a)) next()
        else { Updates.go(a, true); Updates.load(a.applicationContext) { if (a.shown) next() } }
    }

    private fun next() {
        if (a.packageManager.canRequestPackageInstalls()) { Updates.install(a.applicationContext); return }
        Updates.go(a, true)
        AlertDialog.Builder(a).setTitle("Let RevoScope install its updates").setMessage("Android asks for this once. On the next screen, turn on the switch for RevoScope, then come back here.\n\nAndroid still asks you before each update.")
            .setNegativeButton("Cancel") { _, _ -> Updates.go(a, false) }.setOnCancelListener { Updates.go(a, false) }
            .setPositiveButton("Continue") { _, _ ->
                try { a.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + a.packageName))) }
                catch (e: Exception) { Updates.go(a, false); Updates.tell("This phone doesn't let apps install updates. Download the new version from GitHub instead.") }
            }.show()
    }
}
