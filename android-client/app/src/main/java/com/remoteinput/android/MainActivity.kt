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
import androidx.appcompat.app.AppCompatDelegate
import androidx.core.os.LocaleListCompat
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
                Toast.makeText(this, getString(R.string.lan_fallback), Toast.LENGTH_SHORT).show()
                openRemoteWeb(cfg.hostUrl, "")
            } else Toast.makeText(this, getString(R.string.vpn_needed), Toast.LENGTH_LONG).show()
        }
    }

    private val qrScanLauncher = registerForActivityResult(ScanContract()) { result ->
        val contents = result.contents
        if (!contents.isNullOrBlank()) {
            importFromRawText(contents, source = ImportSource.SCAN)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)

        configRepo = ConfigRepository(this)
        bindViews()
        findViewById<View>(R.id.controlSettings).setOnClickListener {
            startActivity(Intent(this, RemoteWebActivity::class.java).putExtra(RemoteWebActivity.EXTRA_SETTINGS, true))
        }
        findViewById<View>(R.id.languageChoice).setOnClickListener {
            val locales = AppCompatDelegate.getApplicationLocales()
            val selected = when (if (locales.isEmpty) null else locales[0]?.language) {
                "zh" -> 1
                "en" -> 2
                else -> 0
            }
            val choices = arrayOf(getString(R.string.lang_auto), "简体中文", "English")
            MaterialAlertDialogBuilder(this)
                .setTitle(R.string.lang_title)
                .setSingleChoiceItems(choices, selected) { dialog, index ->
                    dialog.dismiss()
                    if (index != selected) {
                        val tags = arrayOf("", "zh-CN", "en")
                        AppCompatDelegate.setApplicationLocales(LocaleListCompat.forLanguageTags(tags[index]))
                    }
                }
                .setNegativeButton(R.string.cancel_action, null)
                .show()
        }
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
            toggle.text = if (open) getString(R.string.hide_config) else getString(R.string.manual_config)
        }
        showManual(savedInstanceState?.getBoolean("manualOpen") == true)
        toggle.setOnClickListener { showManual(manual.visibility != View.VISIBLE) }
        loadSavedConfig()
        setupClickListeners()
        observeVpnState()
        if (savedInstanceState == null) handleIncomingIntent(intent)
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

    override fun onResume() {
        super.onResume()
        // The WebView may have redeemed the invitation since we left this screen.
        refreshPairedHostUi()
    }

    private fun pendingInvite(cfg: AppConfig) =
        devices.matches(cfg.hostUrl) && devices.invitation(devices.pin).isNotEmpty()

    private fun showConnectionCheck() {
        val cfg = readFormConfig()
        val guide = ConnectionGuide.inspect(cfg, VpnStateStore.status.value, pendingInvite(cfg))
        val safe = guide.report()
        MaterialAlertDialogBuilder(this)
            .setTitle(R.string.check_connection)
            .setMessage(getString(guide.hint) + "\n\n" + safe)
            .setPositiveButton(R.string.copy_check) { _, _ ->
                val clipboard = getSystemService(ClipboardManager::class.java) ?: return@setPositiveButton
                clipboard.setPrimaryClip(ClipData.newPlainText("AstraFerry", safe))
                Toast.makeText(this, R.string.check_copied, Toast.LENGTH_SHORT).show()
            }
            .setNegativeButton(android.R.string.ok, null)
            .setNeutralButton(R.string.scan_import) { _, _ -> btnScanQr.performClick() }
            .show()
    }

    private fun refreshPairedHostUi(cfg: AppConfig = readFormConfig()) {
        val paired = devices.matches(cfg.hostUrl)
        pairedHostCard.visibility = if (paired) View.VISIBLE else View.GONE
        val pending = pendingInvite(cfg)
        findViewById<TextView>(R.id.pairState).setText(if (pending) R.string.pair_pending else R.string.paired_pc)
        onboardingHint.visibility = if (paired && !pending) View.GONE else View.VISIBLE
        onboardingHint.setText(if (pending) R.string.check_invite else R.string.pair_help)
        forgetPhone.visibility = if (paired || devices.pin.isNotEmpty()) View.VISIBLE else View.GONE
        if (paired) {
            val cleanHost = cfg.hostUrl.removePrefix("http://").removePrefix("https://").trimEnd('/')
            val lan = devices.lan
            pairedHostAddress.text = if (lan.isNotEmpty() && !cleanHost.startsWith("$lan:")) {
                getString(R.string.lan_address, cleanHost, lan)
            } else {
                cleanHost
            }
            pairedHostMesh.text = if (cfg.networkName.isNotBlank()) {
                getString(R.string.mesh_address, cfg.networkName)
            } else {
                getString(R.string.trusted_lan)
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
        findViewById<View>(R.id.connectionCheck).setOnClickListener { showConnectionCheck() }
        btnPasteConfig.setOnClickListener {
            val clipText = readClipboardText()
            if (clipText.isNullOrBlank()) {
                Toast.makeText(this, getString(R.string.empty_clip), Toast.LENGTH_SHORT).show()
                return@setOnClickListener
            }
            importFromRawText(clipText, source = ImportSource.CLIPBOARD)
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
                .setTitle(getString(R.string.forget_title))
                .setMessage(getString(R.string.forget_body))
                .setNegativeButton(getString(R.string.cancel_action), null)
                .setPositiveButton(getString(R.string.forget_action)) { _, _ ->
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
                Toast.makeText(this, getString(R.string.scan_first), Toast.LENGTH_LONG).show()
                return@setOnClickListener
            }
            onConnectAndControlClicked(login = true)
        }

        btnDirectOpen.setOnClickListener { openDirect(readFormConfig()) }

        btnStopVpn.setOnClickListener {
            pendingAutoOpenWeb = false
            EasyTierVpnService.stop(this)
        }

        peersInfoText.setOnClickListener {
            val firstPeerIp = VpnStateStore.status.value.peers.firstOrNull()?.ipv4 ?: return@setOnClickListener
            val suggested = ConfigUriParser.peerUrl(firstPeerIp, readFormConfig().hostUrl) ?: return@setOnClickListener
            inputHostUrl.setText(suggested)
            configRepo.save(readFormConfig())
            Toast.makeText(this, getString(R.string.filled_host, suggested), Toast.LENGTH_SHORT).show()
        }

        btnToggleLogs.setOnClickListener {
            logsExpanded = !logsExpanded
            updateLogsVisibility()
        }

        btnCopyLogs.setOnClickListener {
            val text = VpnStateStore.logs.value.joinToString("\n")
            if (text.isNotEmpty()) {
                MaterialAlertDialogBuilder(this)
                    .setMessage(R.string.logs_warning)
                    .setNegativeButton(R.string.cancel_action, null)
                    .setNeutralButton(R.string.check_connection) { _, _ -> showConnectionCheck() }
                    .setPositiveButton(R.string.copy_logs) { _, _ ->
                        val cm = getSystemService(ClipboardManager::class.java) ?: return@setPositiveButton
                        cm.setPrimaryClip(ClipData.newPlainText("remoteinput_logs", text))
                        Toast.makeText(this, R.string.logs_copied, Toast.LENGTH_SHORT).show()
                    }.show()
            }
        }
    }

    private fun handleIncomingIntent(intent: Intent?) {
        val dataUri = intent?.dataString ?: return
        if (dataUri.startsWith("remoteinput://", ignoreCase = true)) {
            importFromRawText(dataUri, source = ImportSource.LINK)
        }
    }

    private enum class ImportSource(val label: Int) {
        SCAN(R.string.scan_source), CLIPBOARD(R.string.clipboard_source), LINK(R.string.link_source)
    }

    private fun importFromRawText(rawText: String, source: ImportSource) {
        val sourceLabel = getString(source.label)
        val parsed = ConfigUriParser.parse(rawText)
        if (parsed == null) {
            Toast.makeText(
                this,
                getString(R.string.invalid_import, sourceLabel),
                Toast.LENGTH_LONG,
            ).show()
            return
        }
        applyParsedConfig(parsed, source)
    }

    private fun validLanAddress(value: String): Boolean {
        val pieces = value.split('.')
        return pieces.size == 4 && pieces.all { it.length in 1..3 && it.all(Char::isDigit) && it.toIntOrNull() in 0..255 }
    }

    private fun applyParsedConfig(parsed: ParsedImportConfig, source: ImportSource) {
        val sourceLabel = getString(source.label)
        if (parsed.pin != null || parsed.invite != null) {
            val format = Regex("[A-Za-z0-9_-]{43}")
            val uri = runCatching { java.net.URI(parsed.hostUrl.orEmpty()) }.getOrNull()
            if (source != ImportSource.SCAN || uri?.host == null || uri.port !in 1..65534 ||
                !format.matches(parsed.pin.orEmpty()) || !format.matches(parsed.invite.orEmpty()) ||
                (parsed.lan != null && !validLanAddress(parsed.lan))) {
                Toast.makeText(this, getString(R.string.scan_add), Toast.LENGTH_LONG).show()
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
            filled.add(getString(R.string.network_label))
        }
        parsed.networkSecret?.let {
            inputNetworkSecret.setText(it)
            filled.add(getString(R.string.secret_label))
        }
        parsed.peer?.let { importedPeer ->
            val effectivePeer = if (AppConfig.isRetiredDefaultPeerSpec(importedPeer)) {
                VpnStateStore.appendLog("导入的旧公共节点 ($importedPeer) 已下线，自动切换为可用节点 ${AppConfig.DEFAULT_PEER}")
                AppConfig.DEFAULT_PEER
            } else {
                importedPeer
            }
            inputPeer.setText(effectivePeer)
            filled.add(getString(R.string.peer_label))
        }
        parsed.hostUrl?.let {
            inputHostUrl.setText(it)
            filled.add(getString(R.string.host_label))
        }
        parsed.pairCode?.let {
            inputPairCode.setText(it)
            filled.add(getString(R.string.code_label))
        }

        val savedCfg = readFormConfig()
        configRepo.save(savedCfg)
        refreshPairedHostUi(savedCfg)
        val summary = if (filled.isEmpty()) getString(R.string.no_fields) else getString(R.string.imported_fields, sourceLabel, filled.joinToString(", "))
        statusDetailText.text = summary
        Toast.makeText(this, summary, Toast.LENGTH_SHORT).show()
        VpnStateStore.appendLog(summary)
        if (parsed.pin != null) onConnectAndControlClicked()
    }

    private fun openDirect(cfg: AppConfig) {
        loginHost = null
        val normalized = ConfigUriParser.normalizeHostUrl(cfg.hostUrl)
        if (normalized == null) {
            showConnectionCheck()
            return
        }
        inputHostUrl.setText(normalized)
        configRepo.save(cfg.copy(hostUrl = normalized))
        openRemoteWeb(normalized, cfg.pairCode)
    }

    private fun onConnectAndControlClicked(login: Boolean = false) {
        loginHost = null
        val rawCfg = readFormConfig()
        if (!login && ConnectionGuide.useDirect(rawCfg)) {
            openDirect(rawCfg)
            return
        }
        if (rawCfg.networkName.isEmpty() || rawCfg.networkSecret.isEmpty()) {
            Toast.makeText(this, getString(R.string.need_mesh), Toast.LENGTH_LONG).show()
            return
        }
        val peers = EasyTierTomlBuilder.parsePeers(rawCfg.peer)
        val badPeer = EasyTierTomlBuilder.validatePeers(peers)
        if (badPeer != null) {
            Toast.makeText(this, getString(R.string.invalid_peer, badPeer), Toast.LENGTH_LONG).show()
            return
        }

        val normalizedHost = if (rawCfg.hostUrl.isNotEmpty()) {
            ConfigUriParser.normalizeHostUrl(rawCfg.hostUrl) ?: run {
                Toast.makeText(this, getString(R.string.need_https), Toast.LENGTH_LONG).show()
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
                Toast.makeText(this, getString(R.string.mesh_ready), Toast.LENGTH_LONG).show()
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
                logViewer.text = if (lines.isEmpty()) getString(R.string.no_logs) else lines.joinToString("\n")
                updateLogsVisibility()
            }
        }
    }

    private fun renderVpnStatus(status: VpnStatus) {
        statusDetailText.text = if (status.phase == VpnPhase.DISCONNECTED) getString(R.string.vpn_stopped) else status.statusMessage

        when (status.phase) {
            VpnPhase.DISCONNECTED -> {
                styleBadge(getString(R.string.mesh_idle), R.color.status_idle, R.color.status_idle_bg)
                connectingProgress.visibility = View.GONE
                btnStopVpn.visibility = View.GONE
                btnConnectAndControl.isEnabled = true
                btnConnectAndControl.text = getString(R.string.connect_control)
                errorBanner.visibility = View.GONE
            }
            VpnPhase.STARTING_CORE, VpnPhase.WAITING_VIRTUAL_IP -> {
                styleBadge(getString(R.string.mesh_pending), R.color.status_amber, R.color.status_amber_bg)
                connectingProgress.visibility = View.VISIBLE
                btnStopVpn.visibility = View.VISIBLE
                btnConnectAndControl.isEnabled = false
                btnConnectAndControl.text = getString(R.string.mesh_starting)
                errorBanner.visibility = View.GONE
            }
            VpnPhase.CONNECTED -> {
                styleBadge(getString(R.string.mesh_connected), R.color.accent_green, R.color.accent_green_bg)
                connectingProgress.visibility = View.GONE
                btnStopVpn.visibility = View.VISIBLE
                btnConnectAndControl.isEnabled = true
                btnConnectAndControl.text = getString(R.string.open_control)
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
                styleBadge(getString(R.string.failed_connect), R.color.status_red, R.color.status_red_bg)
                connectingProgress.visibility = View.GONE
                btnStopVpn.visibility = View.GONE
                btnConnectAndControl.isEnabled = true
                btnConnectAndControl.text = getString(R.string.retry_connect)
                errorBanner.visibility = View.VISIBLE
                errorBanner.text = status.errorMessage ?: getString(R.string.unknown_failure)
                // Keep detailed network logs private until explicitly expanded.
            }
        }

        if (!status.virtualIpv4.isNullOrBlank()) {
            virtualIpText.visibility = View.VISIBLE
            virtualIpText.text = getString(R.string.local_virtual_ip, status.virtualIpv4)
        } else {
            virtualIpText.visibility = View.GONE
        }

        if (status.peers.isNotEmpty()) {
            peersInfoText.visibility = View.VISIBLE
            val peerList = status.peers.joinToString("  ·  ") {
                val route = getString(if (it.isDirectP2p) R.string.peer_route_p2p else R.string.peer_route_relay)
                "${it.hostname} (${it.ipv4} · $route)"
            }
            peersInfoText.text = getString(R.string.known_peers, peerList)
        } else {
            peersInfoText.visibility = View.GONE
        }
    }

    private fun resolveTargetHostUrl(cfg: AppConfig, status: VpnStatus): String? {
        if (cfg.hostUrl.isNotBlank()) return ConfigUriParser.normalizeHostUrl(cfg.hostUrl)
        val peerIp = status.peers.firstOrNull()?.ipv4 ?: return null
        val suggested = ConfigUriParser.peerUrl(peerIp, cfg.hostUrl) ?: return null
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
        btnToggleLogs.text = if (logsExpanded) getString(R.string.hide_logs) else getString(R.string.show_logs)
        logViewer.visibility = if (logsExpanded) View.VISIBLE else View.GONE
        btnCopyLogs.visibility = if (logsExpanded && hasLogs) View.VISIBLE else View.GONE
    }

    private fun showPeerPresetDialog() {
        val names = resources.getStringArray(R.array.peer_names)
        val labels = AppConfig.PEER_PRESETS.mapIndexed { index, peer ->
            "${names.getOrElse(index) { peer.label }}\n${peer.uri}"
        }.toTypedArray()
        MaterialAlertDialogBuilder(this)
            .setTitle(getString(R.string.pick_peer))
            .setItems(labels) { _, which ->
                val preset = AppConfig.PEER_PRESETS[which]
                inputPeer.setText(preset.uri)
                configRepo.save(readFormConfig())
                Toast.makeText(this, getString(R.string.selected_peer, names.getOrElse(which) { preset.label }), Toast.LENGTH_SHORT).show()
                VpnStateStore.appendLog("手动切换公共节点: ${preset.uri}")
            }
            .setNegativeButton(getString(R.string.cancel_action), null)
            .show()
    }

    private fun readClipboardText(): String? {
        val cm = getSystemService(Context.CLIPBOARD_SERVICE) as? ClipboardManager ?: return null
        val clip = cm.primaryClip ?: return null
        if (clip.itemCount == 0) return null
        return clip.getItemAt(0)?.coerceToText(this)?.toString()
    }
}
