plugins {
    id("com.android.application") version "8.5.2" apply false
    id("org.jetbrains.kotlin.android") version "1.9.25" apply false
}

// Windows non-ASCII project paths (e.g. D:\项目目录) break Gradle TestWorker classpath JAR loading.
// Redirect intermediate build outputs to an ASCII temp directory on Windows when needed.
if (System.getProperty("os.name").lowercase().contains("win") &&
    rootDir.absolutePath.any { it.code > 127 }
) {
    val asciiBuildRoot = java.io.File(System.getProperty("java.io.tmpdir"), "remote-input-android-build")
    layout.buildDirectory.set(java.io.File(asciiBuildRoot, "root"))
    subprojects {
        layout.buildDirectory.set(java.io.File(asciiBuildRoot, name))
    }
}
