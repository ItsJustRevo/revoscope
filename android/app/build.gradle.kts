import java.util.Properties

plugins { id("com.android.application") }

// The release key isn't in this repository. REVOSCOPE_SIGNING points to a file with storeFile, storePassword, keyAlias and keyPassword.
// Without it the release build comes out unsigned, and Android won't install it until you sign it with a key of your own.
val signing = System.getenv("REVOSCOPE_SIGNING")?.let { f -> Properties().apply { file(f).inputStream().use { load(it) } } }

android {
    namespace = "com.itsjustrevo.revoscope"
    compileSdk = 36
    defaultConfig {
        applicationId = "com.itsjustrevo.revoscope"
        minSdk = 29
        targetSdk = 36
        versionCode = 14720   // 1.47.2: major, two digits of minor, patch, and a spare digit for test builds
        versionName = "1.47.2"
    }
    signingConfigs {
        if (signing != null) create("release") {
            storeFile = file(signing.getProperty("storeFile")); storePassword = signing.getProperty("storePassword")
            keyAlias = signing.getProperty("keyAlias"); keyPassword = signing.getProperty("keyPassword")
        }
    }
    buildTypes { release { isMinifyEnabled = false; if (signing != null) signingConfig = signingConfigs.getByName("release") } }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    dependenciesInfo { includeInApk = false }
}

dependencies { implementation("com.google.android.gms:play-services-code-scanner:16.1.0") }
