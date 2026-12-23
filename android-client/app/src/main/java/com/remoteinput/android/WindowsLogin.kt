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
    Toast.makeText(this, "正在验证 EasyTier 登录地址…", Toast.LENGTH_SHORT).show()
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
                "未能通过专用组网验证。请确认电脑使用内置 EasyTier 启动，已用新版二维码授权。", Toast.LENGTH_LONG).show()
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
        .setPrimaryClip(ClipData.newPlainText("远程电脑", address))
    Toast.makeText(this, "已复制电脑地址 $address", Toast.LENGTH_SHORT).show()
}

private fun AppCompatActivity.installGuide(address: String) {
    AlertDialog.Builder(this)
        .setTitle("需要微软 Windows App")
        .setMessage("EasyTier 已验证电脑 $address。手机没有可打开的 Windows App。\n\n安装后回到这里再点「Windows 登录与管理」。也可以在可信的远程桌面客户端添加电脑，名称填 $address。保持组网连接，用 Windows 账户密码登录。")
        .setNegativeButton("返回", null)
        .setNeutralButton("复制地址") { _, _ -> copyHost(address) }
        .setPositiveButton("去安装") { _, _ ->
            val store = Intent(Intent.ACTION_VIEW, Uri.parse("market://details?id=$WINDOWS_APP"))
                .setPackage("com.android.vending")
            if (!tryLaunch(store) && !tryLaunch(Intent(Intent.ACTION_VIEW,
                    Uri.parse("https://play.google.com/store/apps/details?id=$WINDOWS_APP")))) {
                Toast.makeText(this, "无法打开商店，请从微软官方渠道获取 Windows App", Toast.LENGTH_LONG).show()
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
    val steps = if (supportsLink) "若没有自动连接，请在 Windows App 中添加电脑，名称填 $address。"
                else "当前版本需要手动添加电脑。打开后点「＋」添加电脑，粘贴地址 $address。"
    AlertDialog.Builder(this)
        .setTitle("用 Windows 账户登录")
        .setMessage("已验证 $address。$steps\n\n请使用账户密码，本机 PIN 无法在此输入。请在远程桌面内发起管理员操作。切换会话或断开控屏可能让实体屏亮起。")
        .setNegativeButton("取消", null)
        .setNeutralButton("复制地址") { _, _ -> copyHost(address) }
        .setPositiveButton(if (supportsLink) "打开 Windows App" else "复制并打开") { _, _ ->
            if (supportsLink && tryLaunch(direct)) return@setPositiveButton
            if (launcher != null) {
                copyHost(address)
                if (tryLaunch(launcher)) return@setPositiveButton
            }
            installGuide(address)
        }.show()
}
