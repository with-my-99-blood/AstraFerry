plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "com.remoteinput.android"
    compileSdk = 34

    defaultConfig {
        applicationId = "com.remoteinput.android"
        minSdk = 26
        targetSdk = 34
        versionCode = 10
        resValue("string", "app_name", "星渡")
        versionName = rootProject.file("../VERSION").readText().trim()
        resValue("string", "build_label", "AstraFerry  /  $versionName")

        ndk {
            abiFilters += listOf("arm64-v8a")
        }
    }

    sourceSets["main"].assets.srcDir("../../lan-host/web")

    val releaseStorePath = System.getenv("REMOTE_INPUT_ANDROID_KEYSTORE")?.trim().orEmpty()
    val releaseStorePassword = System.getenv("REMOTE_INPUT_ANDROID_STORE_PASSWORD").orEmpty()
    val releaseKeyAlias = System.getenv("REMOTE_INPUT_ANDROID_KEY_ALIAS")
        ?.trim()
        ?.takeIf { it.isNotEmpty() }
        ?: "remote-input-release"
    val releaseKeyPassword = System.getenv("REMOTE_INPUT_ANDROID_KEY_PASSWORD")
        ?.takeIf { it.isNotEmpty() }
        ?: releaseStorePassword
    val hasReleaseSigning = releaseStorePath.isNotEmpty() && releaseStorePassword.isNotEmpty()

    if (hasReleaseSigning) {
        val keystoreFile = file(releaseStorePath)
        require(keystoreFile.isFile) {
            "REMOTE_INPUT_ANDROID_KEYSTORE does not exist: $releaseStorePath"
        }
        signingConfigs {
            create("release") {
                storeFile = keystoreFile
                storePassword = releaseStorePassword
                keyAlias = releaseKeyAlias
                keyPassword = releaseKeyPassword
                enableV1Signing = false
                enableV2Signing = true
                enableV3Signing = true
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
            // Never fall back to debug signing. Remain unsigned unless a publisher
            // keystore is explicitly supplied via environment variables.
            signingConfig = if (hasReleaseSigning) signingConfigs.getByName("release") else null
        }
        debug {
            applicationIdSuffix = ".preview"
            resValue("string", "app_name", "星渡预览")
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

    packaging {
        jniLibs {
            useLegacyPackaging = true
        }
    }

    testOptions {
        unitTests.isReturnDefaultValues = true
        unitTests.all {
            it.jvmArgs("-Dfile.encoding=UTF-8")
        }
    }
}

dependencies {
    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("com.google.android.material:material:1.12.0")
    implementation("androidx.activity:activity-ktx:1.9.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.8.1")
    implementation("com.journeyapps:zxing-android-embedded:4.3.0")
    implementation("com.google.zxing:core:3.5.3")

    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303")
}
