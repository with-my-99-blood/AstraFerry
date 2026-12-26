package com.remoteinput.android

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.graphics.drawable.GradientDrawable
import android.net.VpnService
import android.os.Bundle
import android.view.View
import android.widget.ProgressBar
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.lifecycle.lifecycleScope
import com.google.android.material.button.MaterialButton
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.google.android.material.textfield.TextInputEditText
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import com.remoteinput.android.model.AppConfig
import com.remoteinput.android.model.ConfigRepository
import com.remoteinput.android.model.ConfigUriParser
import com.remoteinput.android.model.ParsedImportConfig
import com.remoteinput.android.vpn.EasyTierTomlBuilder
import com.remoteinput.android.vpn.EasyTierVpnService
import com.remoteinput.android.vpn.VpnPhase
import com.remoteinput.android.vpn.VpnStateStore
import com.remoteinput.android.vpn.VpnStatus
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.launch

class MainActivity : AppCompatActivity() {

    private val devices by lazy { DeviceStore(this) }
    private lateinit var configRepo: ConfigRepository
    private var currentInstanceId: String = ""

    private lateinit var statusBadge: TextView
    private lateinit var pairedHostCard: View
    private lateinit var pairedHostMesh: TextView
    private lateinit var pairedHostAddress: TextView
    private lateinit var onboardingHint: TextView
    private lateinit var forgetPhone: MaterialButton
    private lateinit var btnPasteConfig: MaterialButton
    private lateinit var btnScanQr: MaterialButton
    private lateinit var inputNetworkName: TextInputEditText
    private lateinit var inputNetworkSecret: TextInputEditText
    private lateinit var inputPeer: TextInputEditText
    private lateinit var btnSelectPeerPreset: TextView
    private lateinit var inputHostUrl: TextInputEditText
    private lateinit var inputPairCode: TextInputEditText
    private lateinit var btnConnectAndControl: MaterialButton
    private lateinit var btnDirectOpen: MaterialButton
    private lateinit var btnStopVpn: MaterialButton
    private lateinit var connectingProgress: ProgressBar
    private lateinit var statusDetailText: TextView
    private lateinit var virtualIpText: TextView
    private lateinit var peersInfoText: TextView
    private lateinit var errorBanner: TextView
    private lateinit var btnToggleLogs: TextView
    private lateinit var btnCopyLogs: TextView
    private lateinit var logViewer: TextView

    private var logsExpanded = false
    private var pendingAutoOpenWeb = false
    private var loginHost: String? = null
    private var pendingStartConfig: AppConfig? = null

    private val vpnPermissionLauncher = registerForActivityResult(
        ActivityResultContracts.StartActivityForResult()
    ) { result ->
        val cfg = pendingStartConfig
        pendingStartConfig = null
        if (result.resultCode == RESULT_OK && cfg != null) {
            startVpnAndAwaitWeb(cfg)
        } else {
            pendingAutoOpenWeb = false
            if (loginHost == null && cfg != null && devices.matches(cfg.hostUrl) && devices.lan.isNotEmpty()) {
                Toast.makeText(this, "未开启组网，尝试局域网连接", Toast.LENGTH_SHORT).show()
                openRemoteWeb(cfg.hostUrl, "")
            } else Toast.makeText(this, "需要授予 VPN 权限才能启用内置 EasyTier 组网", Toast.LENGTH_LONG).show()
        }
    }

    private val qrScanLauncher = registerForActivityResult(ScanContract()) { result ->
        val contents = result.contents
        if (!contents.isNullOrBlank()) {
            importFromRawText(contents, sourceLabel = "扫码")
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)

        configRepo = ConfigRepository(this)
        bindViews()
        val rootContent = findViewById<View>(R.id.rootContent)
        val baseLeft = rootContent.paddingLeft
        val baseTop = rootContent.paddingTop
        val baseRight = rootContent.paddingRight
        val baseBottom = rootContent.paddingBottom
        ViewCompat.setOnApplyWindowInsetsListener(rootContent) { view, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            view.setPadding(baseLeft + bars.left, baseTop + bars.top, baseRight + bars.right, baseBottom + bars.bottom)
            insets
        }
        val manual = findViewById<View>(R.id.manualConfig)
        val toggle = findViewById<MaterialButton>(R.id.toggleConfig)
        fun showManual(open: Boolean) {
            manual.visibility = if (open) View.VISIBLE else View.GONE
            toggle.text = if (open) "收起手动配置  ▴" else "手动配置网络与主机  ▾"
        }
        showManual(savedInstanceState?.getBoolean("manualOpen") == true)
        toggle.setOnClickListener { showManual(manual.visibility != View.VISIBLE) }
        loadSavedConfig()
        setupClickListeners()
        observeVpnState()
        handleIncomingIntent(intent)
    }

    override fun onSaveInstanceState(outState: Bundle) {
        outState.putBoolean("manualOpen", findViewById<View>(R.id.manualConfig).visibility == View.VISIBLE)
        super.onSaveInstanceState(outState)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleIncomingIntent(intent)
    }

    private fun bindViews() {
        statusBadge = findViewById(R.id.statusBadge)
        pairedHostCard = findViewById(R.id.pairedHostCard)
        pairedHostMesh = findViewById(R.id.pairedHostMesh)
        pairedHostAddress = findViewById(R.id.pairedHostAddress)
        onboardingHint = findViewById(R.id.onboardingHint)
        forgetPhone = findViewById(R.id.forgetPhone)
        btnPasteConfig = findViewById(R.id.btnPasteConfig)
        btnScanQr = findViewById(R.id.btnScanQr)
        inputNetworkName = findViewById(R.id.inputNetworkName)
        inputNetworkSecret = findViewById(R.id.inputNetworkSecret)
        inputPeer = findViewById(R.id.inputPeer)
        btnSelectPeerPreset = findViewById(R.id.btnSelectPeerPreset)
        inputHostUrl = findViewById(R.id.inputHostUrl)
        inputPairCode = findViewById(R.id.inputPairCode)
        btnConnectAndControl = findViewById(R.id.btnConnectAndControl)
        btnDirectOpen = findViewById(R.id.btnDirectOpen)
        btnStopVpn = findViewById(R.id.btnStopVpn)
        connectingProgress = findViewById(R.id.connectingProgress)
        statusDetailText = findViewById(R.id.statusDetailText)
        virtualIpText = findViewById(R.id.virtualIpText)
        peersInfoText = findViewById(R.id.peersInfoText)
        errorBanner = findViewById(R.id.errorBanner)
        btnToggleLogs = findViewById(R.id.btnToggleLogs)
        btnCopyLogs = findViewById(R.id.btnCopyLogs)
        logViewer = findViewById(R.id.logViewer)
    }

    private fun loadSavedConfig() {
        val cfg = configRepo.load()
        currentInstanceId = cfg.instanceId
        inputNetworkName.setText(cfg.networkName)
        inputNetworkSecret.setText(cfg.networkSecret)
        inputPeer.setText(cfg.peer)
        inputHostUrl.setText(cfg.hostUrl)
        inputPairCode.setText(cfg.pairCode)
        refreshPairedHostUi(cfg)
    }

    private fun refreshPairedHostUi(cfg: AppConfig = readFormConfig()) {
        val paired = devices.matches(cfg.hostUrl)
        pairedHostCard.visibility = if (paired) View.VISIBLE else View.GONE
        onboardingHint.visibility = if (paired) View.GONE else View.VISIBLE
        forgetPhone.visibility = if (paired || devices.pin.isNotEmpty()) View.VISIBLE else View.GONE
        if (paired) {
            val cleanHost = cfg.hostUrl.removePrefix("http://").removePrefix("https://").trimEnd('/')
            val lan = devices.lan
            pairedHostAddress.text = if (lan.isNotEmpty() && !cleanHost.startsWith("$lan:")) {
                "$cleanHost  ·  局域网 $lan"
            } else {
                cleanHost
            }
            pairedHostMesh.text = if (cfg.networkName.isNotBlank()) {
                "组网：${cfg.networkName}"
            } else {
                "局域网已认证主机"
            }
        }
    }

    private fun readFormConfig(): AppConfig {
        return AppConfig(
            networkName = inputNetworkName.text?.toString().orEmpty().trim(),
            networkSecret = inputNetworkSecret.text?.toString().orEmpty().trim(),
            peer = inputPeer.text?.toString().orEmpty().trim().ifBlank { AppConfig.DEFAULT_PEER },
            hostUrl = inputHostUrl.text?.toString().orEmpty().trim(),
            pairCode = inputPairCode.text?.toString().orEmpty().trim(),
            instanceId = currentInstanceId,
        )
    }

    private fun setupClickListeners() {
        btnPasteConfig.setOnClickListener {
            val clipText = readClipboardText()
            if (clipText.isNullOrBlank()) {
                Toast.makeText(this, "剪贴板为空，请先在电脑端点击「复制手机组网参数」", Toast.LENGTH_SHORT).show()
                return@setOnClickListener
            }
            importFromRawText(clipText, sourceLabel = "剪贴板")
        }

        btnScanQr.setOnClickListener {
            val options = ScanOptions().apply {
                setDesiredBarcodeFormats(ScanOptions.QR_CODE)
                setPrompt(getString(R.string.scan_prompt))
                setBeepEnabled(false)
                setOrientationLocked(true)
                setCaptureActivity(PortraitCaptureActivity::class.java)
            }
            qrScanLauncher.launch(options)
        }

        btnSelectPeerPreset.setOnClickListener {
            showPeerPresetDialog()
        }

        forgetPhone.setOnClickListener {
            MaterialAlertDialogBuilder(this)
                .setTitle("忘记本机保存的配对？")
                .setMessage("会清除手机上的设备凭据和组网配置。要撤销电脑授权，请到电脑端的「已配对设备」操作。")
                .setNegativeButton("取消", null)
                .setPositiveButton("忘记") { _, _ ->
                    devices.forget()
                    configRepo.save(AppConfig(instanceId = currentInstanceId))
                    loadSavedConfig()
                }
                .show()
        }
        btnConnectAndControl.setOnClickListener {
            onConnectAndControlClicked()
        }
        findViewById<android.widget.Button>(R.id.windowsLogin).setOnClickListener {
            val cfg = readFormConfig()
            if (!devices.matches(cfg.hostUrl) || cfg.networkName.isBlank() ||
                ConfigUriParser.extractHostIp(cfg.hostUrl) != "10.126.126.1") {
                Toast.makeText(this, "请先用电脑的专用异地组网二维码完成添加手机", Toast.LENGTH_LONG).show()
                return@setOnClickListener
            }
            onConnectAndControlClicked(login = true)
        }

        btnDirectOpen.setOnClickListener {
            loginHost = null
            val cfg = readFormConfig()
            val normalizedHost = ConfigUriParser.normalizeHostUrl(cfg.hostUrl)
            if (normalizedHost == null) {
                Toast.makeText(this, "请先填写有效的电脑地址（如 http://192.168.1.10:18443）", Toast.LENGTH_LONG).show()
                return@setOnClickListener
            }
            val updated = cfg.copy(hostUrl = normalizedHost)
            inputHostUrl.setText(normalizedHost)
            configRepo.save(updated)
            openRemoteWeb(normalizedHost, updated.pairCode)
        }

        btnStopVpn.setOnClickListener {
            pendingAutoOpenWeb = false
            EasyTierVpnService.stop(this)
        }

        peersInfoText.setOnClickListener {
            val firstPeerIp = VpnStateStore.status.value.peers.firstOrNull()?.ipv4 ?: return@setOnClickListener
            val suggested = ConfigUriParser.normalizeHostUrl("$firstPeerIp:${AppConfig.DEFAULT_PORT}") ?: return@setOnClickListener
            inputHostUrl.setText(suggested)
            configRepo.save(readFormConfig())
            Toast.makeText(this, "已将电脑地址填入 $suggested", Toast.LENGTH_SHORT).show()
        }

        btnToggleLogs.setOnClickListener {
            logsExpanded = !logsExpanded
            updateLogsVisibility()
        }

        btnCopyLogs.setOnClickListener {
            val text = VpnStateStore.logs.value.joinToString("\n")
            if (text.isNotEmpty()) {
                val cm = getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager
                cm?.setPrimaryClip(ClipData.newPlainText("remoteinput_logs", text))
                Toast.makeText(this, "已复制运行日志", Toast.LENGTH_SHORT).show()
            }
        }
    }

    private fun handleIncomingIntent(intent: Intent?) {
        val dataUri = intent?.dataString ?: return
        if (dataUri.startsWith("remoteinput://", ignoreCase = true)) {
            importFromRawText(dataUri, sourceLabel = "深度链接")
        }
    }

    private fun importFromRawText(rawText: String, sourceLabel: String) {
        val parsed = ConfigUriParser.parse(rawText)
        if (parsed == null) {
            Toast.makeText(
                this,
                "${sourceLabel}内容不是有效的 remoteinput://mesh 配置或受支持的 HTTP(S) 地址",
                Toast.LENGTH_LONG,
            ).show()
            return
        }
        applyParsedConfig(parsed, sourceLabel)
    }

    private fun validLanAddress(value: String): Boolean {
        val pieces = value.split('.')
        return pieces.size == 4 && pieces.all { it.length in 1..3 && it.all(Char::isDigit) && it.toIntOrNull() in 0..255 }
    }

    private fun applyParsedConfig(parsed: ParsedImportConfig, sourceLabel: String) {
        if (parsed.pin != null || parsed.invite != null) {
            val format = Regex("[A-Za-z0-9_-]{43}")
            val uri = runCatching { java.net.URI(parsed.hostUrl.orEmpty()) }.getOrNull()
            if (sourceLabel != "扫码" || uri?.host == null || uri.port !in 1..65534 ||
                !format.matches(parsed.pin.orEmpty()) || !format.matches(parsed.invite.orEmpty()) ||
                (parsed.lan != null && !validLanAddress(parsed.lan))) {
                Toast.makeText(this, "请用 App 扫描电脑上的添加手机二维码", Toast.LENGTH_LONG).show()
                return
            }
            devices.remember(parsed.hostUrl.orEmpty(), parsed.pin.orEmpty(), parsed.lan.orEmpty(), parsed.invite.orEmpty())
            inputNetworkName.setText(parsed.networkName.orEmpty())
            inputNetworkSecret.setText(parsed.networkSecret.orEmpty())
            inputPeer.setText(parsed.peer ?: AppConfig.DEFAULT_PEER)
            inputPairCode.setText("")
        }
        val filled = mutableListOf<String>()
        parsed.networkName?.let {
            inputNetworkName.setText(it)
            filled.add("网络名")
        }
        parsed.networkSecret?.let {
            inputNetworkSecret.setText(it)
            filled.add("密钥")
        }
        parsed.peer?.let { importedPeer ->
            val effectivePeer = if (AppConfig.isRetiredDefaultPeerSpec(importedPeer)) {
                VpnStateStore.appendLog("导入的旧公共节点 ($importedPeer) 已下线，自动切换为可用节点 ${AppConfig.DEFAULT_PEER}")
                AppConfig.DEFAULT_PEER
            } else {
                importedPeer
            }
            inputPeer.setText(effectivePeer)
            filled.add("节点")
        }
        parsed.hostUrl?.let {
            inputHostUrl.setText(it)
            filled.add("电脑地址")
        }
        parsed.pairCode?.let {
            inputPairCode.setText(it)
            filled.add("配对码")
        }

        val savedCfg = readFormConfig()
        configRepo.save(savedCfg)
        refreshPairedHostUi(savedCfg)
        val summary = if (filled.isEmpty()) "未识别到字段" else "已从${sourceLabel}导入：${filled.joinToString("、")}"
        statusDetailText.text = summary
        Toast.makeText(this, summary, Toast.LENGTH_SHORT).show()
        VpnStateStore.appendLog(summary)
        if (parsed.pin != null) onConnectAndControlClicked()
    }

    private fun onConnectAndControlClicked(login: Boolean = false) {
        loginHost = null
        val rawCfg = readFormConfig()
        if (devices.matches(rawCfg.hostUrl) && rawCfg.networkName.isEmpty()) {
            openRemoteWeb(rawCfg.hostUrl, "")
            return
        }
        if (rawCfg.networkName.isEmpty() || rawCfg.networkSecret.isEmpty()) {
            Toast.makeText(this, "请填写 EasyTier 网络名和网络密钥（或点「粘贴配置」）", Toast.LENGTH_LONG).show()
            return
        }
        val peers = EasyTierTomlBuilder.parsePeers(rawCfg.peer)
        val badPeer = EasyTierTomlBuilder.validatePeers(peers)
        if (badPeer != null) {
            Toast.makeText(this, "公共节点格式无效: $badPeer", Toast.LENGTH_LONG).show()
            return
        }

        val normalizedHost = if (rawCfg.hostUrl.isNotEmpty()) {
            ConfigUriParser.normalizeHostUrl(rawCfg.hostUrl) ?: run {
                Toast.makeText(this, "电脑地址无效，域名和公网地址请使用 HTTPS", Toast.LENGTH_LONG).show()
                return
            }
        } else {
            ""
        }

        val cfg = rawCfg.copy(hostUrl = normalizedHost)
        if (normalizedHost.isNotEmpty()) {
            inputHostUrl.setText(normalizedHost)
        }
        configRepo.save(cfg)

        // If EasyTier VPN is already up with the exact same network credentials, jump straight to WebView.
        if (login) loginHost = cfg.hostUrl
        val currentVpn = VpnStateStore.status.value
        if (currentVpn.phase == VpnPhase.CONNECTED &&
            currentVpn.tunAttached &&
            currentVpn.matchesConfig(cfg.networkName, cfg.networkSecret, cfg.peer)
        ) {
            val resolvedHost = resolveTargetHostUrl(cfg, currentVpn)
            if (resolvedHost != null) {
                openRemoteWeb(resolvedHost, cfg.pairCode)
            } else {
                Toast.makeText(this, "组网已就绪，请填写电脑地址后再次点击控屏", Toast.LENGTH_LONG).show()
            }
            return
        }

        val prepareIntent = VpnService.prepare(this)
        if (prepareIntent != null) {
            pendingStartConfig = cfg
            vpnPermissionLauncher.launch(prepareIntent)
        } else {
            startVpnAndAwaitWeb(cfg)
        }
    }

    private fun startVpnAndAwaitWeb(cfg: AppConfig) {
        val immediate = loginHost == null && devices.matches(cfg.hostUrl) && devices.lan.isNotEmpty()
        pendingAutoOpenWeb = !immediate
        EasyTierVpnService.start(
            context = this,
            networkName = cfg.networkName,
            networkSecret = cfg.networkSecret,
            peer = cfg.peer,
            instanceId = cfg.instanceId,
        )
        // Don't block a working local route on EasyTier DHCP or public peers.
        if (immediate) openRemoteWeb(cfg.hostUrl, "")
    }

    private fun observeVpnState() {
        lifecycleScope.launch {
            VpnStateStore.status.collectLatest { status ->
                renderVpnStatus(status)
            }
        }
        lifecycleScope.launch {
            VpnStateStore.logs.collectLatest { lines ->
                logViewer.text = if (lines.isEmpty()) "暂无日志" else lines.joinToString("\n")
                updateLogsVisibility()
            }
        }
    }

    private fun renderVpnStatus(status: VpnStatus) {
        statusDetailText.text = status.statusMessage

        when (status.phase) {
            VpnPhase.DISCONNECTED -> {
                styleBadge("未组网", R.color.status_idle, R.color.status_idle_bg)
                connectingProgress.visibility = View.GONE
                btnStopVpn.visibility = View.GONE
                btnConnectAndControl.isEnabled = true
                btnConnectAndControl.text = "连接并控屏"
                errorBanner.visibility = View.GONE
            }
            VpnPhase.STARTING_CORE, VpnPhase.WAITING_VIRTUAL_IP -> {
                styleBadge("组网中…", R.color.status_amber, R.color.status_amber_bg)
                connectingProgress.visibility = View.VISIBLE
                btnStopVpn.visibility = View.VISIBLE
                btnConnectAndControl.isEnabled = false
                btnConnectAndControl.text = "正在建立组网…"
                errorBanner.visibility = View.GONE
            }
            VpnPhase.CONNECTED -> {
                styleBadge("已组网", R.color.accent_green, R.color.accent_green_bg)
                connectingProgress.visibility = View.GONE
                btnStopVpn.visibility = View.VISIBLE
                btnConnectAndControl.isEnabled = true
                btnConnectAndControl.text = "进入远程控屏"
                errorBanner.visibility = View.GONE

                if (pendingAutoOpenWeb && status.tunAttached) {
                    val cfg = readFormConfig()
                    val resolvedHost = resolveTargetHostUrl(cfg, status)
                    if (resolvedHost != null) {
                        pendingAutoOpenWeb = false
                        openRemoteWeb(resolvedHost, cfg.pairCode)
                    } else if (status.peers.isNotEmpty()) {
                        pendingAutoOpenWeb = false
                    }
                }
            }
            VpnPhase.ERROR -> {
                loginHost = null
                pendingAutoOpenWeb = false
                styleBadge("连接失败", R.color.status_red, R.color.status_red_bg)
                connectingProgress.visibility = View.GONE
                btnStopVpn.visibility = View.GONE
                btnConnectAndControl.isEnabled = true
                btnConnectAndControl.text = "重试连接并控屏"
                errorBanner.visibility = View.VISIBLE
                errorBanner.text = status.errorMessage ?: "未知错误，请展开运行日志查看详情"
                if (!logsExpanded) {
                    logsExpanded = true
                    updateLogsVisibility()
                }
            }
        }

        if (!status.virtualIpv4.isNullOrBlank()) {
            virtualIpText.visibility = View.VISIBLE
            virtualIpText.text = "本机虚拟 IP: ${status.virtualIpv4}"
        } else {
            virtualIpText.visibility = View.GONE
        }

        if (status.peers.isNotEmpty()) {
            peersInfoText.visibility = View.VISIBLE
            val peerList = status.peers.joinToString("  ·  ") { "${it.hostname} (${it.ipv4})" }
            peersInfoText.text = "已发现对端节点（点此填入电脑地址）: $peerList"
        } else {
            peersInfoText.visibility = View.GONE
        }
    }

    private fun resolveTargetHostUrl(cfg: AppConfig, status: VpnStatus): String? {
        if (cfg.hostUrl.isNotBlank()) return ConfigUriParser.normalizeHostUrl(cfg.hostUrl)
        val peerIp = status.peers.firstOrNull()?.ipv4 ?: return null
        val suggested = ConfigUriParser.normalizeHostUrl("$peerIp:${AppConfig.DEFAULT_PORT}") ?: return null
        inputHostUrl.setText(suggested)
        configRepo.save(cfg.copy(hostUrl = suggested))
        return suggested
    }

    private fun openRemoteWeb(hostUrl: String, pairCode: String) {
        val linked = devices.matches(hostUrl)
        val login = loginHost
        loginHost = null
        if (login != null) {
            if (linked && login == hostUrl) requestWindowsLogin(MobileLink(this, hostUrl), owned = true)
            return
        }
        startActivity(RemoteWebActivity.createIntent(this, hostUrl, if (linked) "" else pairCode)
            .putExtra("linked", linked))
    }

    private fun styleBadge(label: String, textColorRes: Int, bgColorRes: Int) {
        statusBadge.text = label
        statusBadge.setTextColor(ContextCompat.getColor(this, textColorRes))
        val bg = (statusBadge.background?.mutate() as? GradientDrawable) ?: GradientDrawable().apply {
            cornerRadius = 999f
        }
        bg.setColor(ContextCompat.getColor(this, bgColorRes))
        statusBadge.background = bg
    }

    private fun updateLogsVisibility() {
        val hasLogs = VpnStateStore.logs.value.isNotEmpty()
        btnToggleLogs.text = if (logsExpanded) "收起运行日志 ▴" else "展开运行日志 ▾"
        logViewer.visibility = if (logsExpanded) View.VISIBLE else View.GONE
        btnCopyLogs.visibility = if (logsExpanded && hasLogs) View.VISIBLE else View.GONE
    }

    private fun showPeerPresetDialog() {
        val labels = AppConfig.PEER_PRESETS.map { "${it.label}\n${it.uri}" }.toTypedArray()
        MaterialAlertDialogBuilder(this)
            .setTitle("选择可用公共节点")
            .setItems(labels) { _, which ->
                val preset = AppConfig.PEER_PRESETS[which]
                inputPeer.setText(preset.uri)
                configRepo.save(readFormConfig())
                Toast.makeText(this, "已切换公共节点：${preset.label}", Toast.LENGTH_SHORT).show()
                VpnStateStore.appendLog("手动切换公共节点: ${preset.uri}")
            }
            .setNegativeButton("取消", null)
            .show()
    }

    private fun readClipboardText(): String? {
        val cm = getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager ?: return null
        val clip = cm.primaryClip ?: return null
        if (clip.itemCount == 0) return null
        return clip.getItemAt(0)?.coerceToText(this)?.toString()
    }
}
