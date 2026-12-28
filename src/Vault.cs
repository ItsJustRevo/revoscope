// RevoScope - Unlock PC: how the Windows password is locked away. Used by the window (locks it) and the phone link (opens it for a moment).
// A random key encrypts the password, and only the phone can give that key back: it is wrapped for an RSA key the phone unlocks with a fingerprint.
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

static class Vault
{
    static readonly byte[] Head = { 0x30, 0x82, 0x01, 0x22, 0x30, 0x0D, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01, 0x05, 0x00, 0x03, 0x82, 0x01, 0x0F, 0x00, 0x30, 0x82, 0x01, 0x0A, 0x02, 0x82, 0x01, 0x01, 0x00 };
    static readonly byte[] Tail = { 0x02, 0x03, 0x01, 0x00, 0x01 };
    public const int Wrap = 256, Most = 2048;
    public static byte[] Bytes(string b64) { try { return Convert.FromBase64String(b64 ?? ""); } catch (FormatException) { return new byte[0]; } }
    public static bool Fits(string key) { byte[] b = Bytes(key); return b.Length == 294 && b.Take(33).SequenceEqual(Head) && b.Skip(289).SequenceEqual(Tail) && (b[33] & 0x80) != 0; }   // RSA 2048 the way Android writes it, nothing else
    static byte[] Part(byte[] key, string use) { using (HMACSHA256 h = new HMACSHA256(key)) return h.ComputeHash(Encoding.ASCII.GetBytes("RevoScope unlock " + use)); }
    static bool Same(byte[] a, byte[] b) { if (a.Length != b.Length) return false; int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0; }
    public static byte[] Plain(string domain, string user, string password) { return Encoding.Unicode.GetBytes(domain + "\0" + user + "\0" + password + "\0"); }

    // wrapped key 256, start value 16, the encrypted sign-in, check value 32
    public static string Seal(string phoneKey, byte[] plain)
    {
        if (!Fits(phoneKey) || plain.Length < 8 || plain.Length > Most) throw new CryptographicException("Can't lock this sign-in.");
        byte[] key = new byte[32], iv = new byte[16]; using (RNGCryptoServiceProvider r = new RNGCryptoServiceProvider()) { r.GetBytes(key); r.GetBytes(iv); }
        byte[] enc = Part(key, "encrypt"), mac = Part(key, "check");
        try
        {
            byte[] wrap; using (RSACng rsa = new RSACng()) { rsa.ImportParameters(new RSAParameters { Modulus = Bytes(phoneKey).Skip(33).Take(256).ToArray(), Exponent = new byte[] { 1, 0, 1 } }); wrap = rsa.Encrypt(key, RSAEncryptionPadding.OaepSHA1); }
            using (Aes a = Aes.Create()) { a.Mode = CipherMode.CBC; a.Padding = PaddingMode.PKCS7; using (ICryptoTransform t = a.CreateEncryptor(enc, iv)) { byte[] body = wrap.Concat(iv).Concat(t.TransformFinalBlock(plain, 0, plain.Length)).ToArray(); using (HMACSHA256 h = new HMACSHA256(mac)) return Convert.ToBase64String(body.Concat(h.ComputeHash(body)).ToArray()); } }
        }
        finally { Array.Clear(key, 0, 32); Array.Clear(enc, 0, 32); Array.Clear(mac, 0, 32); }
    }
    public static bool Whole(string sealed_) { int n = Bytes(sealed_).Length; return n >= Wrap + 16 + 16 + 32 && n <= Wrap + 16 + Most + 16 + 32 && (n - Wrap - 48) % 16 == 0; }
    public static string WrapOf(string sealed_) { return Convert.ToBase64String(Bytes(sealed_), 0, Wrap); }
    public static byte[] Open(string sealed_, byte[] key)   // null when the key isn't the right one. The caller clears the answer
    {
        if (!Whole(sealed_) || key.Length != 32) return null; byte[] b = Bytes(sealed_), enc = Part(key, "encrypt"), mac = Part(key, "check"); int body = b.Length - 32;
        try
        {
            using (HMACSHA256 h = new HMACSHA256(mac)) if (!Same(h.ComputeHash(b, 0, body), b.Skip(body).ToArray())) return null;
            using (Aes a = Aes.Create()) { a.Mode = CipherMode.CBC; a.Padding = PaddingMode.PKCS7; using (ICryptoTransform t = a.CreateDecryptor(enc, b.Skip(Wrap).Take(16).ToArray())) return t.TransformFinalBlock(b, Wrap + 16, body - Wrap - 16); }
        }
        catch (CryptographicException) { return null; }
        finally { Array.Clear(enc, 0, 32); Array.Clear(mac, 0, 32); }
    }
}
