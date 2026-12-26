package com.remoteinput.android

import com.remoteinput.android.model.ConfigUriParser
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.util.Log
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.webkit.ConsoleMessage
import android.webkit.PermissionRequest
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.appcompat.app.AppCompatActivity
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.google.android.material.button.MaterialButton
import com.remoteinput.android.vpn.VpnStateStore
import org.json.JSONObject

/**
 * Full-screen immersive hardware-accelerated WebView hosting the RemoteInput WebRTC console.
 */
class RemoteWebActivity : AppCompatActivity() {

    private lateinit var webView: WebView
    private lateinit var fullscreenContainer: FrameLayout
    private lateinit var overlayContainer: LinearLayout
    private lateinit var overlayProgress: ProgressBar
    private lateinit var overlayTitle: TextView
    private lateinit var overlayMessage: TextView
    private lateinit var overlayActions: LinearLayout
    private lateinit var btnOverlayRetry: MaterialButton
    private lateinit var btnOverlayBack: MaterialButton

    private val mainHandler = Handler(Looper.getMainLooper())
    private var mobile: MobileLink? = null
    private var targetUrl: String = ""
    private var pairCode: String = ""
    private var autoRetryCount = 0
    private var pairCodeInjected = false
    private var lastBackPressMs = 0L

    private var customView: View? = null
    private var customViewCallback: WebChromeClient.CustomViewCallback? = null

    private val autoRetryRunnable = Runnable {
        if (!isFinishing && !isDestroyed) {
            loadTargetUrl(resetRetries = false)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableImmersiveDisplay()
        setContentView(R.layout.activity_remote_web)

        targetUrl = ConfigUriParser.normalizeHostUrl(intent.getStringExtra(EXTRA_HOST_URL).orEmpty()).orEmpty()
        pairCode = intent.getStringExtra(EXTRA_PAIR_CODE).orEmpty().trim()
        if (targetUrl.isEmpty()) {
            Toast.makeText(this, "地址无效，非私网地址请使用 HTTPS", Toast.LENGTH_SHORT).show()
            finish()
            return
        }

        if (intent.getBooleanExtra("linked", false)) {
            mobile = MobileLink(this, targetUrl)
            pairCode = ""
        }

        webView = findViewById(R.id.remoteWebView)
        fullscreenContainer = findViewById(R.id.fullscreenContainer)
        overlayContainer = findViewById(R.id.overlayContainer)
        overlayProgress = findViewById(R.id.overlayProgress)
        overlayTitle = findViewById(R.id.overlayTitle)
        overlayMessage = findViewById(R.id.overlayMessage)
        overlayActions = findViewById(R.id.overlayActions)
        btnOverlayRetry = findViewById(R.id.btnOverlayRetry)
        btnOverlayBack = findViewById(R.id.btnOverlayBack)

        btnOverlayRetry.setOnClickListener { loadTargetUrl(resetRetries = true) }
        btnOverlayBack.setOnClickListener { finish() }

        setupWebView()
        setupBackProtection()
        loadTargetUrl(resetRetries = true)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        if (mobile != null || intent.getBooleanExtra("linked", false)) {
            recreate()
            return
        }
        val newUrl = ConfigUriParser.normalizeHostUrl(intent.getStringExtra(EXTRA_HOST_URL).orEmpty()).orEmpty()
        val newCode = intent.getStringExtra(EXTRA_PAIR_CODE).orEmpty().trim()
        if (newUrl.isNotEmpty() && (newUrl != targetUrl || newCode != pairCode)) {
            targetUrl = newUrl
            pairCode = newCode
            pairCodeInjected = false
            loadTargetUrl(resetRetries = true)
        }
    }

    private fun enableImmersiveDisplay() {
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            window.attributes = window.attributes.apply {
                layoutInDisplayCutoutMode =
                    WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
            }
        }
        hideSystemBars()
    }

    private fun hideSystemBars() {
        val controller = WindowInsetsControllerCompat(window, window.decorView)
        controller.systemBarsBehavior =
            WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        controller.hide(WindowInsetsCompat.Type.systemBars())
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) {
            hideSystemBars()
        }
    }

    override fun onResume() {
        super.onResume()
        hideSystemBars()
        webView.onResume()
    }

    override fun onPause() {
        webView.onPause()
        super.onPause()
    }

    @Suppress("SetJavaScriptEnabled")
    private fun setupWebView() {
        webView.setBackgroundColor(Color.BLACK)
        webView.setLayerType(View.LAYER_TYPE_HARDWARE, null)
        webView.overScrollMode = View.OVER_SCROLL_NEVER

        webView.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            databaseEnabled = true
            mediaPlaybackRequiresUserGesture = false
            mixedContentMode = WebSettings.MIXED_CONTENT_COMPATIBILITY_MODE
            useWideViewPort = true
            loadWithOverviewMode = true
            setSupportZoom(false)
            builtInZoomControls = false
            displayZoomControls = false
            cacheMode = WebSettings.LOAD_NO_CACHE
            allowFileAccess = false
            allowContentAccess = false
        }
        webView.clearCache(true)

        webView.webChromeClient = object : WebChromeClient() {
            override fun onPermissionRequest(request: PermissionRequest) {
                // This controller only receives media.
                request.deny()
            }

            override fun onShowCustomView(view: View?, callback: CustomViewCallback?) {
                if (view == null) return
                if (customView != null) {
                    callback?.onCustomViewHidden()
                    return
                }
                customView = view
                customViewCallback = callback
                fullscreenContainer.removeAllViews()
                fullscreenContainer.addView(
                    view,
                    FrameLayout.LayoutParams(
                        ViewGroup.LayoutParams.MATCH_PARENT,
                        ViewGroup.LayoutParams.MATCH_PARENT,
                    ),
                )
                fullscreenContainer.visibility = View.VISIBLE
                webView.visibility = View.GONE
                hideSystemBars()
            }

            override fun onHideCustomView() {
                exitCustomFullscreen()
            }

            override fun onConsoleMessage(consoleMessage: ConsoleMessage): Boolean {
                if (consoleMessage.messageLevel() == ConsoleMessage.MessageLevel.ERROR) {
                    Log.w(TAG, "JS Error: ${consoleMessage.message()} (${consoleMessage.lineNumber()})")
                }
                return super.onConsoleMessage(consoleMessage)
            }
        }

        webView.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): android.webkit.WebResourceResponse? {
                if (request.url.scheme.equals("http", ignoreCase = true) &&
                    (mobile != null || !sameOrigin(request.url.toString()))) {
                    return android.webkit.WebResourceResponse("text/plain", "UTF-8", 403,
                        "Forbidden", emptyMap(), byteArrayOf().inputStream())
                }
                return mobile?.intercept(request.url) ?: super.shouldInterceptRequest(view, request)
            }

            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                if (mobile != null && request.isForMainFrame && request.hasGesture() &&
                    request.url.toString() == "remoteinput://system-login") {
                    mobile?.let { requestWindowsLogin(it) }
                }
                return mobile != null || !sameOrigin(request.url.toString())
            }

            private var mainFrameFailed = false

            override fun onPageStarted(view: WebView?, url: String?, favicon: android.graphics.Bitmap?) {
                mainFrameFailed = false
            }

            override fun onPageFinished(view: WebView?, url: String?) {
                if (mainFrameFailed) return
                mainHandler.removeCallbacks(autoRetryRunnable)
                autoRetryCount = 0
                overlayContainer.visibility = View.GONE
                hideSystemBars()
                if (mobile == null && sameOrigin(url.orEmpty())) maybeInjectPairCode()
            }

            override fun onReceivedError(
                view: WebView?,
                request: WebResourceRequest?,
                error: WebResourceError?,
            ) {
                if (request?.isForMainFrame != true) return
                mainFrameFailed = true
                val errText = error?.description?.toString().orEmpty().ifBlank { "网络连接失败" }
                handleMainFrameFailure(errText)
            }
        }
    }

    private fun sameOrigin(url: String): Boolean = runCatching {
        val expected = java.net.URI(targetUrl)
        val actual = java.net.URI(url)
        actual.scheme == expected.scheme && actual.host != null && actual.host == expected.host && actual.port == expected.port
    }.getOrDefault(false)

    private fun loadTargetUrl(resetRetries: Boolean) {
        mainHandler.removeCallbacks(autoRetryRunnable)
        if (resetRetries) {
            autoRetryCount = 0
        }
        showLoadingOverlay(
            title = if (autoRetryCount == 0) "正在连接电脑控屏页面…" else "组网链路握手完成中，重试 ($autoRetryCount/$MAX_AUTO_RETRIES)…",
            message = targetUrl,
        )
        webView.loadUrl(if (mobile != null) "https://controller.invalid/" else targetUrl)
    }

    private fun handleMainFrameFailure(errorDesc: String) {
        VpnStateStore.appendLog("WebView 加载失败 ($targetUrl): $errorDesc")
        if (autoRetryCount < MAX_AUTO_RETRIES) {
            autoRetryCount++
            showLoadingOverlay(
                title = "等待主机响应，自动重试 ($autoRetryCount/$MAX_AUTO_RETRIES)…",
                message = "$targetUrl\n($errorDesc)",
            )
            mainHandler.removeCallbacks(autoRetryRunnable)
            mainHandler.postDelayed(autoRetryRunnable, AUTO_RETRY_DELAY_MS)
        } else {
            showErrorOverlay(
                title = "无法打开电脑控屏页面",
                message = "目标地址: $targetUrl\n原因: $errorDesc\n\n请确认电脑端「星渡」已点击启动，且组网 IP 一致。",
            )
        }
    }

    private fun maybeInjectPairCode() {
        val code = pairCode.trim()
        if (code.isEmpty() || pairCodeInjected) return
        pairCodeInjected = true

        val quotedCode = JSONObject.quote(code)
        val js = """
            (function() {
                var code = $quotedCode;
                var input = document.getElementById('pair-code');
                var form = document.getElementById('pair-form');
                if (!input) return 'missing';
                if (input.disabled) return 'busy';
                input.value = code;
                input.dispatchEvent(new Event('input', { bubbles: true }));
                var btn = document.getElementById('connect');
                if (form && btn && !btn.disabled) {
                    setTimeout(function() {
                        if (!btn.disabled && input.value === code) {
                            if (typeof form.requestSubmit === 'function') {
                                form.requestSubmit();
                            } else {
                                btn.click();
                            }
                        }
                    }, 220);
                    return 'submitted';
                }
                return 'filled';
            })();
        """.trimIndent()

        webView.evaluateJavascript(js) { rawResult ->
            val result = rawResult?.trim('"').orEmpty()
            when (result) {
                "submitted" -> Toast.makeText(this, "已自动填入配对码并连接", Toast.LENGTH_SHORT).show()
                "filled" -> Toast.makeText(this, "已自动填入配对码", Toast.LENGTH_SHORT).show()
                "missing" -> {
                    copyToClipboard(code)
                    Toast.makeText(this, "配对码已复制到剪贴板", Toast.LENGTH_SHORT).show()
                }
            }
        }
    }

    private fun copyToClipboard(text: String) {
        val clipboard = getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager ?: return
        clipboard.setPrimaryClip(ClipData.newPlainText("pair_code", text))
    }

    private fun showLoadingOverlay(title: String, message: String) {
        overlayContainer.visibility = View.VISIBLE
        overlayProgress.visibility = View.VISIBLE
        overlayActions.visibility = View.GONE
        overlayTitle.text = title
        overlayMessage.text = message
    }

    private fun showErrorOverlay(title: String, message: String) {
        overlayContainer.visibility = View.VISIBLE
        overlayProgress.visibility = View.GONE
        overlayActions.visibility = View.VISIBLE
        overlayTitle.text = title
        overlayMessage.text = message
    }

    private fun exitCustomFullscreen() {
        customView?.let { fullscreenContainer.removeView(it) }
        customView = null
        customViewCallback?.onCustomViewHidden()
        customViewCallback = null
        fullscreenContainer.visibility = View.GONE
        webView.visibility = View.VISIBLE
        hideSystemBars()
    }

    private fun setupBackProtection() {
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                val now = System.currentTimeMillis()
                if (now - lastBackPressMs <= DOUBLE_BACK_EXIT_MS) {
                    if (customView != null) {
                        exitCustomFullscreen()
                    }
                    finish()
                } else {
                    lastBackPressMs = now
                    Toast.makeText(
                        this@RemoteWebActivity,
                        "再按一次返回配置页（组网会在后台保持连接）",
                        Toast.LENGTH_SHORT,
                    ).show()
                }
            }
        })
    }

    override fun onDestroy() {
        mainHandler.removeCallbacks(autoRetryRunnable)
        if (customView != null) {
            exitCustomFullscreen()
        }
        mobile?.close()
        webView.stopLoading()
        webView.loadUrl("about:blank")
        (webView.parent as? ViewGroup)?.removeView(webView)
        webView.destroy()
        super.onDestroy()
    }

    companion object {
        private const val TAG = "RemoteWebActivity"
        private const val MAX_AUTO_RETRIES = 3
        private const val AUTO_RETRY_DELAY_MS = 1600L
        private const val DOUBLE_BACK_EXIT_MS = 2000L

        const val EXTRA_HOST_URL = "host_url"
        const val EXTRA_PAIR_CODE = "pair_code"

        fun createIntent(context: Context, hostUrl: String, pairCode: String): Intent {
            return Intent(context, RemoteWebActivity::class.java).apply {
                putExtra(EXTRA_HOST_URL, hostUrl)
                putExtra(EXTRA_PAIR_CODE, pairCode)
            }
        }
    }
}
