package main

import (
	"context"
	"crypto/tls"
	"errors"
	"flag"
	"fmt"
	"log"
	"net"
	"net/http"
	"net/netip"
	"net/url"
	"os"
	"os/signal"
	"strings"
	"syscall"
	"time"

	"remoteinput/lan-host/internal/rendezvous"
	"remoteinput/lan-host/web"
)

func main() {
	if err := run(); err != nil {
		log.Print(err)
		os.Exit(1)
	}
}

func run() error {
	listen := flag.String("listen", "127.0.0.1:8770", "TCP address for the pairing service")
	origin := flag.String("origin", "", "public HTTPS origin, e.g. https://pair.example.com")
	dev := flag.Bool("dev-loopback", false, "allow HTTP on a loopback interface for testing")
	proxy := flag.Bool("behind-proxy", false, "accept loopback HTTP from a trusted TLS reverse proxy preserving Host")
	cert := flag.String("tls-cert", "", "HTTPS certificate PEM")
	key := flag.String("tls-key", "", "HTTPS private key PEM")
	stun := flag.String("stun-urls", "", "comma-separated STUN URLs")
	turn := flag.String("turn-urls", "", "comma-separated TURN URLs (requires REMOTE_INPUT_TURN_SECRET)")
	flag.Parse()
	if flag.NArg() != 0 {
		return errors.New("unexpected positional arguments; use --help")
	}
	address, err := netip.ParseAddrPort(*listen)
	if err != nil {
		return errors.New("--listen must be an IP address with a port")
	}
	if (*cert == "") != (*key == "") {
		return errors.New("--tls-cert and --tls-key must be set together")
	}
	var tlsConfig *tls.Config
	if *cert != "" {
		pair, err := tls.LoadX509KeyPair(*cert, *key)
		if err != nil {
			return fmt.Errorf("load HTTPS certificate: %w", err)
		}
		tlsConfig = &tls.Config{MinVersion: tls.VersionTLS12, Certificates: []tls.Certificate{pair}}
	}
	if (*dev || *proxy) && (!address.Addr().IsLoopback() || tlsConfig != nil || (*dev && *proxy)) {
		return errors.New("development and reverse-proxy modes are mutually exclusive and require a loopback listener without local TLS")
	}
	if !*dev && tlsConfig == nil && !*proxy {
		return errors.New("use HTTPS certificate options, --behind-proxy, or --dev-loopback")
	}
	if !*dev {
		parsed, err := url.Parse(*origin)
		if err != nil || parsed.Scheme != "https" || parsed.Host == "" {
			return errors.New("--origin must be the public HTTPS origin")
		}
	}
	listener, err := net.Listen("tcp", *listen)
	if err != nil {
		return fmt.Errorf("listen for pairing requests: %w", err)
	}
	defer listener.Close()
	if *dev {
		if *origin != "" {
			return errors.New("--dev-loopback derives its origin from --listen")
		}
		*origin = "http://" + listener.Addr().String()
	}
	handler, err := rendezvous.New(rendezvous.Config{
		Origin: *origin, EnrollmentKey: os.Getenv("REMOTE_INPUT_ENROLLMENT_KEY"),
		STUNURLs: csv(*stun), TURNURLs: csv(*turn), TURNSecret: os.Getenv("REMOTE_INPUT_TURN_SECRET"),
	}, web.Assets)
	if err != nil {
		return err
	}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	server := &http.Server{
		Handler: handler, TLSConfig: tlsConfig,
		ReadHeaderTimeout: 5 * time.Second, ReadTimeout: 10 * time.Second,
		WriteTimeout: 30 * time.Second, IdleTimeout: 30 * time.Second, MaxHeaderBytes: 8 << 10,
		BaseContext: func(net.Listener) context.Context { return ctx },
	}
	log.Printf("pairing service ready at %s/", *origin)
	if *dev {
		log.Print("development mode: loopback only")
	}
	served := make(chan error, 1)
	go func() {
		if tlsConfig != nil {
			served <- server.ServeTLS(listener, "", "")
		} else {
			served <- server.Serve(listener)
		}
	}()
	select {
	case err := <-served:
		if !errors.Is(err, http.ErrServerClosed) {
			return err
		}
	case <-ctx.Done():
		shutdown, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		return server.Shutdown(shutdown)
	}
	return nil
}

func csv(values string) []string {
	if strings.TrimSpace(values) == "" {
		return nil
	}
	items := strings.Split(values, ",")
	for i := range items {
		items[i] = strings.TrimSpace(items[i])
	}
	return items
}
