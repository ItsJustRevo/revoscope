package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.app.KeyguardManager
import android.hardware.biometrics.BiometricManager
import android.hardware.biometrics.BiometricPrompt
import android.os.Build
import android.os.CancellationSignal
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyInfo
import android.security.keystore.KeyPermanentlyInvalidatedException
import android.security.keystore.KeyProperties
import android.util.Base64
import org.json.JSONObject
import java.security.InvalidAlgorithmParameterException
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.Signature
import java.security.spec.ECGenParameterSpec
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/** Ends an action with a message for the person. */
internal class Stop(val title: String, val why: String) : Exception(why)

/**
 * Changes something on the PC. The PC only accepts it when this phone is allowed to make changes, and when the request is signed
 * by a key that this phone's secure chip releases for one fingerprint at a time, or for the phone's PIN when the person chose that. The signature covers this one change and a number the PC just made up.
 */
class Changer(private val a: MainActivity) {
    private var busy = false

    fun run(pc: Pc, what: String, id: String, title: String, done: (Boolean) -> Unit) {
        if (busy) return
        busy = true
        thread(name = "change") {
            var head = "Done"; var text: String; var ok = false; var sent = false
            try {
                Conn(pc.host, pc.port, pc.finger).use { c ->
                    c.ask(JSONObject().put("op", "hello").put("id", pc.id).put("key", pc.key)); c.patience(20000)
                    val s = signed(c, what, id, title, "This changes your PC")
                    sent = true
                    val d = c.ask(JSONObject().put("op", "change").put("do", what).put("id", id).put("sig", s)).getJSONObject("data")
                    ok = d.optBoolean("done"); text = d.optString("said"); if (!ok) head = "Not changed"
                }
            }
            catch (e: Stop) { head = e.title; text = e.why }
            catch (e: KeyPermanentlyInvalidatedException) { val s = lost(); head = s.title; text = s.why }
            catch (e: Refused) { head = "Not changed"; text = when (e.why) { "app" -> "RevoScope isn't open on the PC. It has to be open or in the tray."; "op" -> "RevoScope on the PC is too old for this. Update it first."; "off" -> "Changes from this phone were turned off on the PC."; else -> "The PC didn't accept the request, so nothing was changed. Try again." } }
            catch (e: Exception) { head = if (sent) "Not sure it worked" else "Nothing was changed"; text = if (!sent) "The PC couldn't be reached, or the check on this phone took too long. Try again." else "The connection to the PC broke off. Check the list to see whether it changed." }
            a.runOnUiThread { busy = false; if (text != "" && !a.isFinishing && !a.isDestroyed) AlertDialog.Builder(a).setTitle(head).setMessage(text).setPositiveButton("OK", null).show(); done(ok) }
        }
    }

    /** The signature for one change, after a fingerprint or PIN. [pin]: already chosen, so a new key does not ask again. */
    internal fun signed(c: Conn, what: String, id: String, title: String, sub: String, pin: Boolean? = null): String {
        var n = c.ask(JSONObject().put("op", "nonce"))
        if (!n.optBoolean("changes")) throw Stop("Changes aren't allowed yet", "On the PC, open RevoScope > Phone Access, click this phone, then Allow Changes. After that, try again here.")
        if (!n.optBoolean("key")) { c.ask(JSONObject().put("op", "enroll").put("key", make(pin ?: choose(false)))); n = c.ask(JSONObject().put("op", "nonce")) }
        val key = key() ?: throw lost()
        val sign = Signature.getInstance("SHA256withECDSA").apply { initSign(key) }
        val s = finger(BiometricPrompt.CryptoObject(sign), title, sub, takesPin(key))?.signature ?: throw Stop("Nothing was changed", "The check was cancelled or didn't work.")
        return Base64.encodeToString(s.apply { update("RevoScope change\n${n.getString("nonce")}\n$what\n$id".toByteArray()) }.sign(), Base64.NO_WRAP)
    }

    private fun lost() = Stop("Set up changes again", "The fingerprints or screen lock on this phone changed, or the app was reinstalled. On the PC, open RevoScope > Phone Access, click this phone, turn changes off and on again, then try again here.")
    internal fun store() = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
    private fun key() = store().getKey("changes", null) as? PrivateKey

    /** Fingerprint only, or the phone's PIN too? Asked once, when a key is made: the secure chip fixes the answer into the key. True for the PIN. Before Android 11 a PIN can't release a key for a single use. */
    internal fun choose(unlock: Boolean): Boolean {
        if (Build.VERSION.SDK_INT < 30) return false
        val finger = a.getSystemService(BiometricManager::class.java).canAuthenticate(BiometricManager.Authenticators.BIOMETRIC_STRONG) == BiometricManager.BIOMETRIC_SUCCESS
        if (!a.getSystemService(KeyguardManager::class.java).isDeviceSecure) throw Stop("No screen lock set up", "Add a fingerprint or a PIN in this phone's Settings first. Changes to the PC need one.")
        val f = CompletableFuture<Boolean?>(); var d: AlertDialog? = null
        a.runOnUiThread {
            try {
                val risk = if (unlock) "Anyone who has this phone and knows its PIN could then unlock your PC and change it." else "Anyone who has this phone and knows its PIN could then change your PC, restart it or shut it down."
                val b = AlertDialog.Builder(a).setTitle(if (finger) "Allow this phone's PIN too?" else "Use this phone's PIN?")
                    .setMessage((if (finger) "" else "This phone has no fingerprint set up that can be used here. ") + "The PIN, pattern or password of this phone can approve it" + (if (finger) " instead of your fingerprint" else "") + ".\n\n$risk\n\nTo choose again later, turn changes off and on for this phone on the PC.")
                    .setNegativeButton("Cancel", null).setOnDismissListener { f.complete(null) }
                if (finger) b.setPositiveButton("Fingerprint Only") { _, _ -> f.complete(false) }.setNeutralButton("Fingerprint or PIN") { _, _ -> f.complete(true) }
                else b.setPositiveButton("Use PIN") { _, _ -> f.complete(true) }
                d = b.show()
            } catch (e: Exception) { f.complete(null) }
        }
        // the PC hangs up after a minute without a word
        return try { f.get(50, TimeUnit.SECONDS) } catch (e: java.util.concurrent.TimeoutException) { a.runOnUiThread { try { d?.dismiss() } catch (x: Exception) { } }; throw e } ?: throw Stop("", "")
    }

    /** What may release a key: 0 seconds means every single use. */
    internal fun guard(p: KeyGenParameterSpec.Builder, pin: Boolean) {
        if (Build.VERSION.SDK_INT >= 30) p.setUserAuthenticationParameters(0, if (pin) KeyProperties.AUTH_BIOMETRIC_STRONG or KeyProperties.AUTH_DEVICE_CREDENTIAL else KeyProperties.AUTH_BIOMETRIC_STRONG)
    }
    internal fun takesPin(k: PrivateKey) = Build.VERSION.SDK_INT >= 30 &&
        KeyFactory.getInstance(k.algorithm, "AndroidKeyStore").getKeySpec(k, KeyInfo::class.java).userAuthenticationType and KeyProperties.AUTH_DEVICE_CREDENTIAL != 0

    internal fun made(key: () -> String): String =
        try { key() } catch (e: InvalidAlgorithmParameterException) { throw Stop("No fingerprint set up", "Add a fingerprint in this phone's Settings first. Changes to the PC need one. Using the phone's PIN instead needs Android 11 or newer.") }

    private fun make(pin: Boolean): String {
        val p = KeyGenParameterSpec.Builder("changes", KeyProperties.PURPOSE_SIGN).setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1")).setDigests(KeyProperties.DIGEST_SHA256).setUserAuthenticationRequired(true)
        guard(p, pin)
        return made { Base64.encodeToString(KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply { initialize(p.build()) }.generateKeyPair().public.encoded, Base64.NO_WRAP) }
    }

    /** Asks for a fingerprint, or the phone's PIN if the key takes it, which lets the secure chip use a key once. Null when it was cancelled. */
    internal fun finger(o: BiometricPrompt.CryptoObject, title: String, sub: String, pin: Boolean): BiometricPrompt.CryptoObject? {
        val f = CompletableFuture<BiometricPrompt.CryptoObject?>()
        a.runOnUiThread {
            try {
                BiometricPrompt.Builder(a).setTitle(title).setSubtitle(sub).apply {
                    if (pin && Build.VERSION.SDK_INT >= 30) setAllowedAuthenticators(BiometricManager.Authenticators.BIOMETRIC_STRONG or BiometricManager.Authenticators.DEVICE_CREDENTIAL)
                    else setNegativeButton("Cancel", a.mainExecutor) { _, _ -> f.complete(null) }
                }.build()
                    .authenticate(o, CancellationSignal(), a.mainExecutor, object : BiometricPrompt.AuthenticationCallback() {
                        override fun onAuthenticationSucceeded(r: BiometricPrompt.AuthenticationResult) { f.complete(r.cryptoObject) }
                        override fun onAuthenticationError(code: Int, text: CharSequence) { f.complete(null) }
                    })
            } catch (e: Exception) { f.complete(null) }
        }
        return f.get()
    }
}
