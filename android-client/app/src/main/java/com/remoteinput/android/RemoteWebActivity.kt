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
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.ViewGroup
import android.view.WindowManager
import android.webkit.ConsoleMessage
import android.webkit.PermissionRequest
import android.content.pm.ActivityInfo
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
    private var localSettings = false
    private var mobile: MobileLink? = null
    private var controllerSensors: ControllerSensors? = null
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
        localSettings = intent.getBooleanExtra(EXTRA_SETTINGS, false)
        if (localSettings) {
            requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
            pairCode = ""
        }
        if (!localSettings && targetUrl.isEmpty()) {
            Toast.makeText(this, getString(R.string.invalid_address), Toast.LENGTH_SHORT).show()
            finish()
            return
        }

        if (!localSettings && intent.getBooleanExtra("linked", false)) {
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

        if (mobile != null) {
            controllerSensors = ControllerSensors(this, { (webView.display?.rotation ?: 0) * 90 }) { script ->
                if (webView.url?.startsWith("https://controller.invalid/") == true) {
                    webView.evaluateJavascript(script, null)
                }
            }
        }
        setupWebView()
        setupBackProtection()
        loadTargetUrl(resetRetries = true)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        if (localSettings || intent.getBooleanExtra(EXTRA_SETTINGS, false) || mobile != null || intent.getBooleanExtra("linked", false)) {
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

    override fun dispatchKeyEvent(event: KeyEvent): Boolean =
        controllerSensors?.key(event) == true || super.dispatchKeyEvent(event)

    override fun dispatchGenericMotionEvent(event: MotionEvent): Boolean =
        controllerSensors?.motion(event) == true || super.dispatchGenericMotionEvent(event)

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        controllerSensors?.focus(hasFocus && !isFinishing && !isDestroyed && resumed)
        if (hasFocus) {
            hideSystemBars()
        }
    }

    private var resumed = false

    override fun onResume() {
        super.onResume()
        hideSystemBars()
        webView.onResume()
        resumed = true
        controllerSensors?.focus(hasWindowFocus())
    }

    override fun onPause() {
        resumed = false
        controllerSensors?.focus(false)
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
                if (localSettings) return controllerAsset(this@RemoteWebActivity, request.url)
                if (request.url.scheme.equals("http", ignoreCase = true) &&
                    (mobile != null || !sameOrigin(request.url.toString()))) {
                    return android.webkit.WebResourceResponse("text/plain", "UTF-8", 403,
                        "Forbidden", emptyMap(), byteArrayOf().inputStream())
                }
                return mobile?.intercept(request.url) ?: super.shouldInterceptRequest(view, request)
            }

            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                if (localSettings) {
                    if (request.isForMainFrame && request.hasGesture() && request.url.toString() == "remoteinput://settings/close") finish()
                    return true
                }
                if (mobile != null && request.isForMainFrame && view.url?.startsWith("https://controller.invalid/") == true) {
                    val mask = request.url.toString().removePrefix("remoteinput://devices/").toIntOrNull()
                    if (mask != null && mask in 0..3) {
                        controllerSensors?.request(mask, request.hasGesture())
                        return true
                    }
                    when (request.url.toString()) {
                        "remoteinput://rotation/landscape" -> {
                            if (request.hasGesture()) requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
                            return true
                        }
                        "remoteinput://rotation/system" -> {
                            requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
                            return true
                        }
                    }
                }
                if (mobile != null && request.isForMainFrame && request.hasGesture() &&
                    request.url.toString() == "remoteinput://system-login") {
                    mobile?.let { requestWindowsLogin(it) }
                }
                return mobile != null || !sameOrigin(request.url.toString())
            }

            private var mainFrameFailed = false

            override fun onPageStarted(view: WebView?, url: String?, favicon: android.graphics.Bitmap?) {
                controllerSensors?.request(0, false)
                mainFrameFailed = false
                if (mobile != null && requestedOrientation == ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE) {
                    requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
                }
            }

            override fun onPageFinished(view: WebView?, url: String?) {
                if (mainFrameFailed) return
                mainHandler.removeCallbacks(autoRetryRunnable)
                autoRetryCount = 0
                overlayContainer.visibility = View.GONE
                hideSystemBars()
                if (!localSettings && mobile == null && sameOrigin(url.orEmpty())) maybeInjectPairCode()
            }

            override fun onReceivedError(
                view: WebView?,
                request: WebResourceRequest?,
                error: WebResourceError?,
            ) {
                if (request?.isForMainFrame != true) return
                mainFrameFailed = true
                val errText = error?.description?.toString().orEmpty().ifBlank { getString(R.string.network_error) }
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
            title = if (localSettings) getString(R.string.control_settings) else if (autoRetryCount == 0) getString(R.string.opening_host) else getString(R.string.host_handshake, autoRetryCount, MAX_AUTO_RETRIES),
            message = targetUrl,
        )
        val language = if (resources.configuration.locales[0].language == "en") "en" else "zh"
        webView.loadUrl(when {
            localSettings -> "https://controller.invalid/?lang=$language&settings=1"
            mobile != null -> "https://controller.invalid/?lang=$language"
            else -> targetUrl
        })
    }

    private fun handleMainFrameFailure(errorDesc: String) {
        VpnStateStore.appendLog("WebView 加载失败 ($targetUrl): $errorDesc")
        if (autoRetryCount < MAX_AUTO_RETRIES) {
            autoRetryCount++
            showLoadingOverlay(
                title = getString(R.string.host_retry, autoRetryCount, MAX_AUTO_RETRIES),
                message = "$targetUrl\n($errorDesc)",
            )
            mainHandler.removeCallbacks(autoRetryRunnable)
            mainHandler.postDelayed(autoRetryRunnable, AUTO_RETRY_DELAY_MS)
        } else {
            showErrorOverlay(
                title = getString(R.string.host_unavailable),
                message = getString(R.string.host_connection_help, targetUrl, errorDesc),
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
                "submitted" -> Toast.makeText(this, getString(R.string.code_submitted), Toast.LENGTH_SHORT).show()
                "filled" -> Toast.makeText(this, getString(R.string.code_filled), Toast.LENGTH_SHORT).show()
                "missing" -> {
                    copyToClipboard(code)
                    Toast.makeText(this, getString(R.string.code_copied), Toast.LENGTH_SHORT).show()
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
                        getString(R.string.back_again),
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
        controllerSensors?.request(0, false)
        controllerSensors = null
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

        const val EXTRA_SETTINGS = "local_settings"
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
