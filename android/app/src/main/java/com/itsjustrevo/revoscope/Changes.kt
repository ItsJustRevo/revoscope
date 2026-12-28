package com.itsjustrevo.revoscope

import android.app.AlertDialog
import android.hardware.biometrics.BiometricManager
import android.hardware.biometrics.BiometricPrompt
import android.os.Build
import android.os.CancellationSignal
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyPermanentlyInvalidatedException
import android.security.keystore.KeyProperties
import android.util.Base64
import org.json.JSONObject
import java.security.InvalidAlgorithmParameterException
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.Signature
import java.security.spec.ECGenParameterSpec
import java.util.concurrent.CompletableFuture
import kotlin.concurrent.thread

/**
 * Changes something on the PC. The PC only accepts it when this phone is allowed to make changes, and when the request is signed
 * by a key that this phone's secure chip releases for one fingerprint at a time. The signature covers this one change and a number the PC just made up.
 */
class Changer(private val a: MainActivity) {
    private class Stop(val title: String, val why: String) : Exception(why)
    private var busy = false

    fun run(pc: Pc, what: String, id: String, title: String, done: (Boolean) -> Unit) {
        if (busy) return
        busy = true
        thread(name = "change") {
            var head = "Done"; var text: String; var ok = false; var sent = false
            try {
                Conn(pc.host, pc.port, pc.finger).use { c ->
                    c.ask(JSONObject().put("op", "hello").put("id", pc.id).put("key", pc.key)); c.patience(20000)
                    var n = c.ask(JSONObject().put("op", "nonce"))
                    if (!n.optBoolean("changes")) throw Stop("Changes aren't allowed yet", "On the PC, open RevoScope > Phone Access, click this phone, then Allow Changes. After that, try again here.")
                    if (!n.optBoolean("key")) { c.ask(JSONObject().put("op", "enroll").put("key", make())); n = c.ask(JSONObject().put("op", "nonce")) }
                    val sign = Signature.getInstance("SHA256withECDSA").apply { initSign(key() ?: throw lost()) }
                    val s = unlock(sign, title).apply { update("RevoScope change\n${n.getString("nonce")}\n$what\n$id".toByteArray()) }.sign()
                    sent = true
                    val d = c.ask(JSONObject().put("op", "change").put("do", what).put("id", id).put("sig", Base64.encodeToString(s, Base64.NO_WRAP))).getJSONObject("data")
                    ok = d.optBoolean("done"); text = d.optString("said"); if (!ok) head = "Not changed"
                }
            }
            catch (e: Stop) { head = e.title; text = e.why }
            catch (e: KeyPermanentlyInvalidatedException) { val s = lost(); head = s.title; text = s.why }
            catch (e: Refused) { head = "Not changed"; text = when (e.why) { "app" -> "RevoScope isn't open on the PC. It has to be open or in the tray."; "op" -> "RevoScope on the PC is too old for this. Update it first."; "off" -> "Changes from this phone were turned off on the PC."; else -> "The PC didn't accept the request, so nothing was changed. Try again." } }
            catch (e: Exception) { head = if (sent) "Not sure it worked" else "Nothing was changed"; text = if (!sent) "The PC couldn't be reached, or the fingerprint check took too long. Try again." else "The connection to the PC broke off. Check the list to see whether it changed." }
            a.runOnUiThread { busy = false; if (text != "" && !a.isFinishing && !a.isDestroyed) AlertDialog.Builder(a).setTitle(head).setMessage(text).setPositiveButton("OK", null).show(); done(ok) }
        }
    }

    private fun lost() = Stop("Set up changes again", "The fingerprints on this phone changed, or the app was reinstalled. On the PC, open RevoScope > Phone Access, click this phone, turn changes off and on again, then try again here.")
    private fun store() = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
    private fun key() = store().getKey("changes", null) as? PrivateKey

    private fun make(): String {
        if (Build.VERSION.SDK_INT >= 30 && a.getSystemService(BiometricManager::class.java).canAuthenticate(BiometricManager.Authenticators.BIOMETRIC_STRONG) != BiometricManager.BIOMETRIC_SUCCESS) throw Stop("No fingerprint set up", "Add a fingerprint in this phone's Settings first. Changes to the PC need one.")
        val p = KeyGenParameterSpec.Builder("changes", KeyProperties.PURPOSE_SIGN).setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1")).setDigests(KeyProperties.DIGEST_SHA256).setUserAuthenticationRequired(true)
        if (Build.VERSION.SDK_INT >= 30) p.setUserAuthenticationParameters(0, KeyProperties.AUTH_BIOMETRIC_STRONG)   // 0: every single use
        try { return Base64.encodeToString(KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply { initialize(p.build()) }.generateKeyPair().public.encoded, Base64.NO_WRAP) }
        catch (e: InvalidAlgorithmParameterException) { throw Stop("No fingerprint set up", "Add a fingerprint in this phone's Settings first. Changes to the PC need one.") }
    }

    private fun unlock(s: Signature, title: String): Signature {
        val f = CompletableFuture<Signature?>()
        a.runOnUiThread {
            try {
                BiometricPrompt.Builder(a).setTitle(title).setSubtitle("This changes your PC").setNegativeButton("Cancel", a.mainExecutor) { _, _ -> f.complete(null) }.build()
                    .authenticate(BiometricPrompt.CryptoObject(s), CancellationSignal(), a.mainExecutor, object : BiometricPrompt.AuthenticationCallback() {
                        override fun onAuthenticationSucceeded(r: BiometricPrompt.AuthenticationResult) { f.complete(r.cryptoObject?.signature) }
                        override fun onAuthenticationError(code: Int, text: CharSequence) { f.complete(null) }
                    })
            } catch (e: Exception) { f.complete(null) }
        }
        return f.get() ?: throw Stop("Nothing was changed", "The fingerprint check was cancelled or didn't work.")
    }
}
