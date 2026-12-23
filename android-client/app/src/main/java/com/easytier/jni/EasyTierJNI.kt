@file:Suppress("unused")

package com.easytier.jni

/**
 * EasyTier Android JNI facade.
 *
 * Package & class name MUST remain `com.easytier.jni.EasyTierJNI` so every
 * `@JvmStatic external fun` binds 1:1 to the `Java_com_easytier_jni_EasyTierJNI_*`
 * dynamic symbols exported by `libeasytier_android_jni.so` (EasyTier v2.6.4).
 */
object EasyTierJNI {
    init {
        System.loadLibrary("easytier_android_jni")
    }

    /** Attach Android VpnService TUN fd to a running EasyTier instance. Returns 0 on success. */
    @JvmStatic
    external fun setTunFd(instanceName: String, fd: Int): Int

    /** Validate TOML configuration string. Returns 0 on success. */
    @JvmStatic
    external fun parseConfig(config: String): Int

    /** Start an EasyTier network instance from TOML configuration. Returns 0 on success. */
    @JvmStatic
    external fun runNetworkInstance(config: String): Int

    /** Retain only the named instances; null or empty stops all instances. Returns 0 on success. */
    @JvmStatic
    external fun retainNetworkInstance(instanceNames: Array<String>?): Int

    /** Stop a single named EasyTier instance. Returns 0 on success. */
    @JvmStatic
    external fun deleteNetworkInstance(instanceName: String): Int

    /** Collect running instance infos as protobuf JSON (`NetworkInstanceRunningInfoMap`). */
    @JvmStatic
    external fun collectNetworkInfos(maxLength: Int): String?

    /** List running instance names and IDs as JSON. */
    @JvmStatic
    external fun listInstances(maxLength: Int): String?

    /** Return latest FFI/JNI error string for the calling thread, or null. */
    @JvmStatic
    external fun getLastError(): String?

    @JvmStatic
    fun stopAllInstances(): Int = retainNetworkInstance(null)
}
