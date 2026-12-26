package main

import (
	"context"
	"crypto/rand"
	"crypto/tls"
	"encoding/base64"
	"errors"
	"flag"
	"fmt"
	"io"
	"log"
	"net"
	"net/http"
	"net/netip"
	"os"
	"os/exec"
	"os/signal"
	"path/filepath"
	"time"

	"remoteinput/lan-host/internal/audio"
	"remoteinput/lan-host/internal/capture"
	"remoteinput/lan-host/web"
)

type config struct {
	listen        string
	advertise     string
	bridge        string
	dryRun        bool
	video         bool
	tlsCert       string
	tlsKey        string
	capture       capture.Config
	game          *localGame
	audio         *audio.Config
	privacyHelper string
	virtualScreen bool
	meshLogin     bool
	speakerMute   bool
	videoProfile  string
	systemDesktop bool
	devicesDir    string
}

var buildVersion = "dev"

func main() {
	if len(os.Args) == 2 && os.Args[1] == "--version" {
		fmt.Println("AstraFerry", buildVersion)
		return
	}
	if audio.RunLoopbackAnchor() {
		return
	}
	if err := run(); err != nil {
		log.Print(err)
		os.Exit(1)
	}
}

func run() error {
	var cfg config
	var mobile, noVideo, stopOnStdin, audioOn, privacyOn bool
	var relayURL string
	var gamePath string
	var audioDevice string
	flag.StringVar(&cfg.listen, "listen", "127.0.0.1:8765", "bind to a local IP address (or 0.0.0.0 / [::] for all interfaces) and port")
	flag.StringVar(&cfg.advertise, "advertise", "", "preferred local IP address to print when listening on all interfaces")
	flag.StringVar(&cfg.bridge, "bridge", "", "path to remote-input-bridge.exe (default: next to host)")
	flag.BoolVar(&mobile, "mobile", false, "serve pinned Android signaling on the next port")
	flag.BoolVar(&cfg.meshLogin, "mesh-login", false, "allow the paired Android login shortcut after launcher firewall verification")
	flag.BoolVar(&cfg.dryRun, "dry-run", false, "process inputs without sending them to Windows")
	flag.BoolVar(&noVideo, "no-video", false, "run without desktop capture")
	flag.StringVar(&relayURL, "relay", "", "pair through this HTTPS rendezvous service instead of the LAN listener")
	flag.StringVar(&gamePath, "game", os.Getenv("REMOTE_INPUT_GAME"), "locally authorized game executable (requires an already elevated host)")
	flag.BoolVar(&audioOn, "audio", false, "send Windows output audio to the paired controller")
	flag.StringVar(&audioDevice, "audio-device", "", "capture this Windows playback endpoint ID instead of the default")
	flag.BoolVar(&cfg.virtualScreen, "virtual-screen", false, "privacy requires one supported active virtual monitor")
	flag.BoolVar(&privacyOn, "privacy", false, "allow the paired controller to enable local screen privacy")
	flag.BoolVar(&cfg.speakerMute, "allow-speaker-mute", false, "allow the paired controller to temporarily mute the Windows default playback device")
	flag.BoolVar(&cfg.systemDesktop, "system-desktop", false, "allow live Default/Winlogon streaming and input when running under LocalSystem service")
	flag.StringVar(&cfg.devicesDir, "devices-dir", "", "optional absolute directory overriding the default paired mobile devices directory")
	flag.BoolVar(&stopOnStdin, "stop-on-stdin", false, "shut down when a supervising launcher closes stdin")
	flag.StringVar(&cfg.tlsCert, "tls-cert", "", "HTTPS certificate PEM")
	flag.StringVar(&cfg.tlsKey, "tls-key", "", "HTTPS private key PEM")
	flag.StringVar(&cfg.capture.FFmpeg, "ffmpeg", "", "path to FFmpeg (default: next to host, then PATH)")
	flag.StringVar(&cfg.capture.NativeCapture, "capture", "", "path to native remote-input-capture.exe (default: next to host)")
	flag.StringVar(&cfg.videoProfile, "profile", "balanced", "video preset: balanced, quality, ultra, data-saver, compatible, custom")
	flag.StringVar(&cfg.capture.Encoder, "encoder", "auto", "video encoder: auto, software, vp8")
	flag.IntVar(&cfg.capture.FPS, "fps", 60, "capture frame rate (overrides profile)")
	flag.IntVar(&cfg.capture.Width, "width", 1280, "maximum capture width (overrides profile)")
	flag.IntVar(&cfg.capture.BitrateKbps, "bitrate", 5000, "video bitrate in kb/s (overrides profile)")
	flag.BoolVar(&cfg.capture.TestPattern, "test-pattern", false, "send a generated test pattern")
	flag.Parse()

	if flag.NArg() != 0 {
		return errors.New("unexpected positional arguments; use --help")
	}
	explicit := make(map[string]bool)
	flag.Visit(func(option *flag.Flag) { explicit[option.Name] = true })
	var err error
	cfg.capture, err = applyVideoProfile(cfg.capture, cfg.videoProfile, explicit)
	if err != nil {
		return err
	}
	cfg.videoProfile = resolveVideoProfileLabel(cfg.videoProfile, cfg.capture, explicit)
	addr, err := netip.ParseAddrPort(cfg.listen)
	if err != nil || !allowedListenAddr(addr.Addr()) {
		return errors.New("--listen must be a local IPv4/IPv6 address, loopback, or wildcard (0.0.0.0 / [::]) with a port")
	}
	var advertiseIP netip.Addr
	if cfg.advertise != "" {
		advertiseIP, err = netip.ParseAddr(cfg.advertise)
		if err != nil || !allowedAdvertiseAddr(advertiseIP) {
			return errors.New("--advertise must be a specific local IPv4 or IPv6 address")
		}
		advertiseIP = advertiseIP.Unmap()
	}
	if noVideo && cfg.capture.TestPattern {
		return errors.New("--no-video cannot be combined with --test-pattern")
	}
	if cfg.systemDesktop && !cfg.dryRun && !canAccessSecureDesktop() {
		return errors.New("--system-desktop requires running under LocalSystem service")
	}
	if cfg.devicesDir != "" && !filepath.IsAbs(cfg.devicesDir) {
		return errors.New("--devices-dir must be an absolute path")
	}
	cfg.video = !noVideo && (!cfg.dryRun || cfg.capture.TestPattern)
	cfg.speakerMute = cfg.speakerMute && !cfg.dryRun
	if (cfg.tlsCert == "") != (cfg.tlsKey == "") {
		return errors.New("--tls-cert and --tls-key must be set together")
	}
	hostPath, err := os.Executable()
	if err != nil {
		return err
	}
	hostDirectory := filepath.Dir(hostPath)
	bridge, err := resolveBridge(cfg.bridge, hostDirectory)
	if err != nil {
		return err
	}
	cfg.bridge = bridge
	// Keep the selected executable out of child process environments.
	_ = os.Unsetenv("REMOTE_INPUT_GAME")
	if gamePath != "" && !cfg.dryRun {
		cfg.game, err = prepareGame(gamePath)
		if err != nil {
			return err
		}
	}
	if cfg.systemDesktop && !cfg.dryRun {
		if explicit["ffmpeg"] || explicit["capture"] {
			return errors.New("--ffmpeg and --capture cannot be overridden with --system-desktop")
		}
		cfg.capture.StrictPaths = true
		if cfg.video {
			nativePath := filepath.Join(hostDirectory, "remote-input-capture.exe")
			if info, err := os.Lstat(nativePath); err == nil && info.Mode().IsRegular() {
				cfg.capture.NativeCapture = nativePath
			}
		}
		if cfg.video || audioOn {
			ffPath := filepath.Join(hostDirectory, "ffmpeg.exe")
			if info, err := os.Lstat(ffPath); err == nil && info.Mode().IsRegular() {
				cfg.capture.FFmpeg = ffPath
			}
		}
	} else {
		if cfg.video && cfg.capture.NativeCapture == "" {
			if companion, err := exec.LookPath(filepath.Join(hostDirectory, "remote-input-capture.exe")); err == nil {
				cfg.capture.NativeCapture = companion
			}
		}
		if (cfg.video || audioOn) && cfg.capture.FFmpeg == "" {
			if companion, err := exec.LookPath(filepath.Join(hostDirectory, "ffmpeg.exe")); err == nil {
				cfg.capture.FFmpeg = companion
			} else if localAppData := os.Getenv("LOCALAPPDATA"); localAppData != "" {
				for _, rel := range []string{
					filepath.Join("RemoteInput", "components", "ffmpeg-9.0.2", "ffmpeg.exe"),
					filepath.Join("RemoteInput", "components", "ffmpeg", "ffmpeg.exe"),
				} {
					if managed, err := exec.LookPath(filepath.Join(localAppData, rel)); err == nil {
						cfg.capture.FFmpeg = managed
						break
					}
				}
			}
		}
	}
	if cfg.video {
		cfg.capture, err = cfg.capture.Prepare()
		if err != nil {
			return err
		}
	}
	if audioOn && (!cfg.dryRun || cfg.capture.TestPattern) {
		configuration, err := (audio.Config{
			FFmpeg: cfg.capture.FFmpeg, StrictPaths: cfg.capture.StrictPaths,
			DeviceID: audioDevice, TestPattern: cfg.capture.TestPattern,
			RequireIndependent: cfg.speakerMute,
		}).Prepare()
		if err != nil {
			return err
		}
		cfg.audio = &configuration
	}
	if cfg.virtualScreen && relayURL != "" {
		return errors.New("virtual screen requires LAN or mesh mode")
	}
	if privacyOn && cfg.video && !cfg.dryRun && !cfg.capture.TestPattern {
		cfg.privacyHelper, err = exec.LookPath(filepath.Join(hostDirectory, "remote-input-privacy.exe"))
		if err != nil {
			return fmt.Errorf("privacy helper not found: %w", err)
		}
	}

	lifetime, cancel := signal.NotifyContext(context.Background(), os.Interrupt)
	defer cancel()
	if stopOnStdin {
		go func() {
			_, _ = io.Copy(io.Discard, os.Stdin)
			cancel()
		}()
	}
	if relayURL != "" {
		return runRemote(lifetime, cfg, relayURL)
	}

	pairing := make([]byte, 24)
	if _, err := rand.Read(pairing); err != nil {
		return fmt.Errorf("generate pairing token: %w", err)
	}
	token := base64.RawURLEncoding.EncodeToString(pairing)
	scheme := "http"
	var tlsConfig *tls.Config
	if cfg.tlsCert != "" {
		cert, err := tls.LoadX509KeyPair(cfg.tlsCert, cfg.tlsKey)
		if err != nil {
			return fmt.Errorf("load HTTPS certificate: %w", err)
		}
		scheme = "https"
		tlsConfig = &tls.Config{MinVersion: tls.VersionTLS12, Certificates: []tls.Certificate{cert}}
	}

	listener, bindIP, err := openLocalListener(addr)
	if err != nil {
		return fmt.Errorf("start local listener: %w", err)
	}
	defer listener.Close()

	_, boundPort, err := net.SplitHostPort(listener.Addr().String())
	if err != nil {
		return fmt.Errorf("inspect local listener: %w", err)
	}
	displayAuthority := listener.Addr().String()
	if bindIP.IsUnspecified() {
		if advertiseIP.IsValid() {
			displayAuthority = net.JoinHostPort(advertiseIP.String(), boundPort)
		} else if best, ok := firstLocalCandidate(bindIP.Is6()); ok {
			displayAuthority = net.JoinHostPort(best.String(), boundPort)
		} else {
			displayAuthority = net.JoinHostPort("127.0.0.1", boundPort)
		}
	}

	service := &hostService{
		cfg: cfg, bindIP: bindIP, authority: listener.Addr().String(),
		scheme: scheme, token: token, lifetime: lifetime,
	}
	if mobile {
		mobileServer, e := service.startMobile(addr, cfg.devicesDir)
		if e != nil {
			log.Printf("mobile unavailable: %v", e)
		} else {
			defer mobileServer.Close()
		}
	}
	httpServer := &http.Server{
		Handler: service.handler(web.Assets), TLSConfig: tlsConfig,
		ReadTimeout: 5 * time.Second, WriteTimeout: 14 * time.Second,
		IdleTimeout: 20 * time.Second, MaxHeaderBytes: 8 << 10,
	}

	fmt.Printf("控制页面  %s://%s/\n配对令牌  %s\n", scheme, displayAuthority, token)
	if bindIP.IsUnspecified() {
		for _, candidate := range localCandidateIPs(bindIP.Is6()) {
			candidateAuthority := net.JoinHostPort(candidate.String(), boundPort)
			if candidateAuthority != displayAuthority {
				fmt.Printf("备选地址  %s://%s/\n", scheme, candidateAuthority)
			}
		}
	}
	fmt.Println("按 Ctrl+C 结束会话。")
	if cfg.dryRun {
		fmt.Println("演练模式。不会向 Windows 发送输入。")
	}
	if cfg.systemDesktop {
		fmt.Println("安全桌面模式已就绪")
	}

	served := make(chan error, 1)
	go func() {
		if tlsConfig != nil {
			served <- httpServer.ServeTLS(listener, "", "")
		} else {
			served <- httpServer.Serve(listener)
		}
	}()
	select {
	case err = <-served:
		cancel()
	case <-lifetime.Done():
	}
	active := service.beginShutdown()
	shutdown, stop := context.WithTimeout(context.Background(), 7*time.Second)
	defer stop()
	if closeErr := httpServer.Shutdown(shutdown); closeErr != nil {
		_ = httpServer.Close()
		log.Printf("close HTTP listener: %v", closeErr)
	}
	if active != nil {
		select {
		case <-active.done:
		case <-shutdown.Done():
			return errors.New("timed out waiting for input release")
		}
	}
	if errors.Is(err, http.ErrServerClosed) {
		return nil
	}
	return err
}

func resolveBridge(path, hostDirectory string) (string, error) {
	if path == "" {
		path = filepath.Join(hostDirectory, "remote-input-bridge.exe")
	}
	path, err := filepath.Abs(path)
	if err != nil {
		return "", err
	}
	if _, err := exec.LookPath(path); err != nil {
		return "", fmt.Errorf("input bridge not found; supply --bridge: %w", err)
	}
	return path, nil
}
