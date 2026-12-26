package com.remoteinput.android

import android.app.AlertDialog
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Intent
import android.net.Uri
import android.widget.Toast
import androidx.appcompat.app.AppCompatActivity
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive

internal fun AppCompatActivity.requestWindowsLogin(link: MobileLink, owned: Boolean = false) {
    Toast.makeText(this, getString(R.string.login_check), Toast.LENGTH_SHORT).show()
    lifecycleScope.launch {
        try {
            val address = withContext(Dispatchers.IO) {
                repeat(3) { attempt ->
                    ensureActive()
                    runCatching { link.verifiedLoginAddress() }.getOrNull()?.let { return@withContext it }
                    if (attempt < 2) delay(1200)
                }
                null
            }
            if (isFinishing || isDestroyed) return@launch
            if (address != null) openWindowsLogin(address)
            else Toast.makeText(this@requestWindowsLogin,
                getString(R.string.login_check_failed), Toast.LENGTH_LONG).show()
        } finally {
            if (owned) link.close()
        }
    }
}

private const val WINDOWS_APP = "com.microsoft.rdc.androidx"

private fun AppCompatActivity.tryLaunch(intent: Intent): Boolean =
    runCatching { startActivity(intent) }.isSuccess

private fun AppCompatActivity.copyHost(address: String) {
    getSystemService(ClipboardManager::class.java)
        .setPrimaryClip(ClipData.newPlainText(getString(R.string.remote_pc), address))
    Toast.makeText(this, getString(R.string.copied_address, address), Toast.LENGTH_SHORT).show()
}

private fun AppCompatActivity.installGuide(address: String) {
    AlertDialog.Builder(this)
        .setTitle(getString(R.string.needs_windows_app))
        .setMessage(getString(R.string.windows_app_help, address))
        .setNegativeButton(getString(R.string.action_back), null)
        .setNeutralButton(getString(R.string.copy_address)) { _, _ -> copyHost(address) }
        .setPositiveButton(getString(R.string.install_app)) { _, _ ->
            val store = Intent(Intent.ACTION_VIEW, Uri.parse("market://details?id=$WINDOWS_APP"))
                .setPackage("com.android.vending")
            if (!tryLaunch(store) && !tryLaunch(Intent(Intent.ACTION_VIEW,
                    Uri.parse("https://play.google.com/store/apps/details?id=$WINDOWS_APP")))) {
                Toast.makeText(this, getString(R.string.store_failure), Toast.LENGTH_LONG).show()
            }
        }.show()
}

private fun AppCompatActivity.openWindowsLogin(address: String) {
    val direct = Intent(Intent.ACTION_VIEW, Uri.parse("rdp://full%20address=s:$address:3389"))
        .setPackage(WINDOWS_APP)
    val launcher = packageManager.getLaunchIntentForPackage(WINDOWS_APP)
    val supportsLink = direct.resolveActivity(packageManager) != null
    if (!supportsLink && launcher == null) {
        installGuide(address)
        return
    }
    val steps = if (supportsLink) getString(R.string.auto_login_steps, address)
                else getString(R.string.manual_login_steps, address)
    AlertDialog.Builder(this)
        .setTitle(getString(R.string.login_title))
        .setMessage(getString(R.string.login_steps, address, steps))
        .setNegativeButton(getString(R.string.cancel_action), null)
        .setNeutralButton(getString(R.string.copy_address)) { _, _ -> copyHost(address) }
        .setPositiveButton(if (supportsLink) R.string.login_open else R.string.copy_and_open) { _, _ ->
            if (supportsLink && tryLaunch(direct)) return@setPositiveButton
            if (launcher != null) {
                copyHost(address)
                if (tryLaunch(launcher)) return@setPositiveButton
            }
            installGuide(address)
        }.show()
}
