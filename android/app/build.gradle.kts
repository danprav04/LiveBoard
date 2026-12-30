import java.io.FileInputStream
import java.util.Properties

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.android)
    alias(libs.plugins.kotlin.compose)
}

val appVersionName: String = (findProperty("versionName") as String?)?.takeIf { it.isNotBlank() } ?: "1.0.0"

fun computeVersionCode(semver: String): Int {
    val clean = semver.substringBefore('-').substringBefore('+')
    val parts = clean.split('.')
    val major = parts.getOrNull(0)?.toIntOrNull() ?: 1
    val minor = parts.getOrNull(1)?.toIntOrNull() ?: 0
    val patch = parts.getOrNull(2)?.toIntOrNull() ?: 0
    return (major * 10000) + (minor * 100) + patch
}

val keystorePropsFile = rootProject.file("keystore.properties")
val keystoreProps = Properties().apply {
    if (keystorePropsFile.exists()) {
        FileInputStream(keystorePropsFile).use(::load)
    }
}

val envKeystorePath = System.getenv("ANDROID_KEYSTORE_PATH")
val envKeystorePassword = System.getenv("ANDROID_KEYSTORE_PASSWORD")
val envKeyAlias = System.getenv("ANDROID_KEY_ALIAS")
val envKeyPassword = System.getenv("ANDROID_KEY_PASSWORD")

val releaseStoreFile: File? = when {
    !envKeystorePath.isNullOrBlank() -> file(envKeystorePath).takeIf { it.exists() }
    !keystoreProps.getProperty("storeFile").isNullOrBlank() ->
        rootProject.file(keystoreProps.getProperty("storeFile")).takeIf { it.exists() }
    else -> null
}

val hasReleaseSigning = releaseStoreFile != null &&
    (!envKeystorePassword.isNullOrBlank() || !keystoreProps.getProperty("storePassword").isNullOrBlank()) &&
    (!envKeyAlias.isNullOrBlank() || !keystoreProps.getProperty("keyAlias").isNullOrBlank()) &&
    (!envKeyPassword.isNullOrBlank() || !keystoreProps.getProperty("keyPassword").isNullOrBlank())

android {
    namespace = "me.danprav.liveboard"
    compileSdk = 36

    defaultConfig {
        applicationId = "me.danprav.liveboard"
        minSdk = 26
        targetSdk = 36
        versionCode = computeVersionCode(appVersionName)
        versionName = appVersionName
        testInstrumentationRunner = "androidx.test.runner.AndroidJUnitRunner"
    }

    signingConfigs {
        if (hasReleaseSigning) {
            create("release") {
                storeFile = releaseStoreFile
                storePassword = envKeystorePassword ?: keystoreProps.getProperty("storePassword")
                keyAlias = envKeyAlias ?: keystoreProps.getProperty("keyAlias")
                keyPassword = envKeyPassword ?: keystoreProps.getProperty("keyPassword")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
            if (hasReleaseSigning) {
                signingConfig = signingConfigs.getByName("release")
            }
        }
        debug {
            isMinifyEnabled = false
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    kotlinOptions {
        jvmTarget = "17"
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }

    testOptions {
        unitTests.isReturnDefaultValues = true
    }

    packaging {
        resources {
            excludes += "/META-INF/{AL2.0,LGPL2.1}"
        }
    }
}

dependencies {
    implementation(libs.androidx.core.ktx)
    implementation(libs.androidx.lifecycle.runtime.ktx)
    implementation(libs.androidx.lifecycle.runtime.compose)
    implementation(libs.androidx.lifecycle.viewmodel.compose)
    implementation(libs.androidx.activity.compose)
    implementation(libs.androidx.datastore.preferences)
    implementation(libs.androidx.exifinterface)

    implementation(platform(libs.androidx.compose.bom))
    implementation(libs.androidx.compose.ui)
    implementation(libs.androidx.compose.ui.graphics)
    implementation(libs.androidx.compose.ui.tooling.preview)
    implementation(libs.androidx.compose.foundation)
    implementation(libs.androidx.compose.material3)
    implementation(libs.androidx.compose.material.icons.extended)
    debugImplementation(libs.androidx.compose.ui.tooling)

    implementation(libs.coil.compose)
    implementation(libs.kotlinx.coroutines.android)

    testImplementation(libs.junit)
    testImplementation(libs.kotlinx.coroutines.test)
}
