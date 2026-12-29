package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.hardware.biometrics.BiometricPrompt
import android.os.Build
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyPermanentlyInvalidatedException
import android.security.keystore.KeyProperties
import android.util.Base64
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Toast
import org.json.JSONObject
import java.security.KeyPairGenerator
import java.security.PrivateKey
import javax.crypto.Cipher
import kotlin.concurrent.thread

/**
 * Unlocks the PC. The PC keeps its Windows password encrypted, and sends the key for it wrapped, so that only this phone can open it:
 * with a key that never leaves the phone's secure chip and needs a fingerprint, or the phone's PIN when the person chose that, every time. The password itself never comes to the phone.
 */
class Locker(private val a: MainActivity, private val changer: Changer) {
    private var busy = false

    /** Makes this phone's lock key and hands its public half to the PC, while Set Up is open there. */
    fun setUp(pc: Pc, done: () -> Unit) = work(pc, done) { c ->
        val pin = changer.choose(true); val key = make(pin)
        c.ask(JSONObject().put("op", "unlock-key").put("key", key).put("sig", changer.signed(c, "unlock-key", key, "Set Up Unlock PC", "Lets this phone unlock your PC", pin)))
        ""
    }

    fun unlock(pc: Pc, done: () -> Unit) = work(pc, done) { c ->
        val s = c.ask(JSONObject().put("op", "unlock"))
        if (s.optString("unlock") != "on") throw Stop("Unlock PC isn't set up", HOW)
        if (!s.optBoolean("locked")) throw Stop("Already unlocked", "The PC isn't on its lock screen.")
        val mine = changer.store().getKey("unlock", null) as? PrivateKey ?: throw lost()
        val cipher = Cipher.getInstance("RSA/ECB/OAEPWithSHA-1AndMGF1Padding").apply { init(Cipher.DECRYPT_MODE, mine) }
        val open = changer.finger(BiometricPrompt.CryptoObject(cipher), "Unlock PC", pc.name, changer.takesPin(mine))?.cipher ?: throw Stop("", "")   // cancelled: nothing to say
        val key = open.doFinal(Base64.decode(s.getString("wrap"), Base64.DEFAULT))
        try { c.ask(JSONObject().put("op", "unlock-go").put("k", Base64.encodeToString(key, Base64.NO_WRAP))) } finally { key.fill(0) }
        for (i in 0 until 20) { Thread.sleep(400); if (!c.ask(JSONObject().put("op", "unlock")).optBoolean("locked")) return@work "Unlocked" }
        throw Stop("Still locked", "The PC took the sign-in, but its lock screen is still there. Look at the PC, or use your PIN.")
    }

    private fun work(pc: Pc, done: () -> Unit, what: (Conn) -> String) {
        if (busy) return
        busy = true
        thread(name = "unlock") {
            var head = ""; var text = ""; var good = ""
            try { Conn(pc.host, pc.port, pc.finger).use { c -> c.ask(JSONObject().put("op", "hello").put("id", pc.id).put("key", pc.key)); c.patience(20000); good = what(c) } }
            catch (e: Stop) { head = e.title; text = e.why }
            catch (e: KeyPermanentlyInvalidatedException) { val s = lost(); head = s.title; text = s.why }
            catch (e: Refused) {
                head = "Not unlocked"
                text = when (e.why) {
                    "password" -> "The Windows password was changed, so the PC deleted the old one. Sign in at the PC, then set up Unlock PC again."
                    "notlocked" -> "The PC isn't on its lock screen anymore."
                    "wait" -> "Too many wrong tries. Wait 10 minutes, or use your PIN at the PC."
                    "account" -> "Windows doesn't let this account sign in right now. Look at the PC."
                    "key" -> lost().why
                    "off" -> HOW
                    "op" -> "RevoScope on the PC is too old for this. Update it first."
                    else -> "The PC didn't accept it. Try again."
                }
            }
            catch (e: Exception) { head = "Not unlocked"; text = "The PC couldn't be reached, or the check on this phone took too long. Try again." }
            a.runOnUiThread {
                busy = false
                if (!a.isFinishing && !a.isDestroyed) { if (text != "") AlertDialog.Builder(a).setTitle(head).setMessage(text).setPositiveButton("OK", null).show() else if (good != "") Toast.makeText(a, good, Toast.LENGTH_SHORT).show() }
                done()
            }
        }
    }

    private fun lost() = Stop("Set up Unlock PC again", "The fingerprints or screen lock on this phone changed, or the app was reinstalled. On the PC, open RevoScope > Phone Access, click this phone, turn Unlock PC off, then set it up again.")

    private fun make(pin: Boolean): String {
        val p = KeyGenParameterSpec.Builder("unlock", KeyProperties.PURPOSE_DECRYPT).setKeySize(2048).setDigests(KeyProperties.DIGEST_SHA1).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_RSA_OAEP).setUserAuthenticationRequired(true)
        changer.guard(p, pin)
        return changer.made { Base64.encodeToString(KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_RSA, "AndroidKeyStore").apply { initialize(p.build()) }.generateKeyPair().public.encoded, Base64.NO_WRAP) }
    }
    companion object { const val HOW = "On the PC, open RevoScope > Phone Access and click this phone. If changes aren't allowed yet, click Allow Changes. Then click Set Up Unlock PC." }
}

class UnlockPage(a: MainActivity) : Page(a, "Unlock PC") {
    private val head = a.label(22f, TEXT, true)
    private val text = a.label(15f, MUTED).apply { setPadding(0, a.dp(8), 0, 0) }
    private val button = a.label(17f, TEXT, true).apply { gravity = Gravity.CENTER; visibility = View.GONE; setOnClickListener { tapped() } }
    private var state = ""; private var working = false
    override val view: View = a.column().apply {
        addView(banner)
        addView(ScrollView(a).apply { addView(a.column().apply { setPadding(a.dp(20), a.dp(8), a.dp(20), a.dp(24)); addView(head); addView(text); addView(button, LinearLayout.LayoutParams(MATCH_PARENT, a.dp(56)).apply { topMargin = a.dp(20) }) }) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
    }
    init { ask = JSONObject().put("op", "unlock") }

    private fun tapped() { if (working) return; working = true; val end = { working = false; a.reask() }; if (state == "setup") a.locker { l, p -> l.setUp(p, end) } else a.locker { l, p -> l.unlock(p, end) } }
    override fun show(o: JSONObject) {
        val locked = o.optBoolean("locked"); state = o.optString("unlock")
        val go = state == "setup" || state == "on" && locked
        val h = when (state) { "setup" -> "Your PC is ready"; "waiting" -> "Finishing on the PC"; "on" -> if (locked) "Your PC is locked" else "Your PC is unlocked"; else -> "Not set up yet" }
        val t = when (state) {
            "setup" -> "Tap Set Up, then choose your fingerprint or this phone's PIN. After that, this phone can unlock the PC."
            "waiting" -> "The PC has this phone's key and is storing the password. If this doesn't change, set it up again on the PC."
            "on" -> if (locked) "Tap Unlock PC, then confirm it's you." else "When it's locked, open this app and tap Unlock PC. It works on your home network."
            else -> Locker.HOW + "\n\nYour Windows password stays on the PC, encrypted. Only this phone can open it, after you confirm it's you."
        }
        if (head.text.toString() != h) head.text = h
        if (text.text.toString() != t) text.text = t
        val b = if (state == "setup") "Set Up" else "Unlock PC"
        if (button.text.toString() != b || button.isEnabled != go) { button.text = b; a.press(button, a.box(if (go) ACCENT else PANEL, 12, LINE)); button.isEnabled = go; button.isClickable = go; button.setTextColor(if (go) 0xFF1B1206.toInt() else MUTED) }
        button.visibility = if (state == "setup" || state == "on") View.VISIBLE else View.GONE
    }
}