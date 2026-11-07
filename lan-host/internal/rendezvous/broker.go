// Package rendezvous exchanges one WebRTC offer and answer per invitation.
// Media and input travel through WebRTC, never through these HTTP endpoints.
package rendezvous

import (
	"context"
	"crypto/hmac"
	"crypto/rand"
	"crypto/sha1"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"io/fs"
	"mime"
	"net"
	"net/http"
	"net/netip"
	"net/url"
	"strconv"
	"strings"
	"sync"
	"time"
)

const (
	inviteTTL      = 3 * time.Minute
	handshakeTTL   = 50 * time.Second
	turnTTL        = 2 * time.Hour
	pollWait       = 15 * time.Second
	offerWait      = 20 * time.Second
	maxInvites     = 128
	maxSDP         = 80 << 10
	maxMessage     = 96 << 10
	inviteAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ"
	inviteChars    = 12
	tokenBytes     = 24

	// The public endpoint has a fixed, bounded guessing budget. Do not use
	// forwarded headers here: a direct client can set them itself.
	claimGlobalPerMinute = 240
	claimSourcePerMinute = 20
)

type Config struct {
	Origin        string
	EnrollmentKey string
	STUNURLs      []string
	TURNURLs      []string
	TURNSecret    string
}

type HostInfo struct {
	Video            bool   `json:"video"`
	DryRun           bool   `json:"dryRun"`
	TestPattern      bool   `json:"testPattern"`
	Game             bool   `json:"game"`
	Audio            bool   `json:"audio"`
	Privacy          bool   `json:"privacy"`
	SpeakerMute      bool   `json:"speakerMute"`
	VideoProfile     string `json:"videoProfile,omitempty"`
	VideoWidth       int    `json:"videoWidth,omitempty"`
	VideoFPS         int    `json:"videoFPS,omitempty"`
	VideoBitrateKbps int    `json:"videoBitrateKbps,omitempty"`
}

type Registration struct {
	Invite    string `json:"invite"`
	HostToken string `json:"hostToken"`
	ExpiresAt int64  `json:"expiresAt"`
}

type ICEServer struct {
	URLs       []string `json:"urls"`
	Username   string   `json:"username,omitempty"`
	Credential string   `json:"credential,omitempty"`
}

type Claim struct {
	HostInfo
	Ticket     string      `json:"ticket"`
	ICEServers []ICEServer `json:"iceServers"`
}

type Description struct {
	Type string `json:"type"`
	SDP  string `json:"sdp"`
}

type PendingOffer struct {
	Offer      Description `json:"offer"`
	ICEServers []ICEServer `json:"iceServers"`
}

type invitation struct {
	info      HostInfo
	code      string
	hostToken string
	expires   time.Time
	dead      chan struct{}

	ticket      string
	clientIP    netip.Addr
	offer       Description
	offerReady  chan struct{}
	answer      Description
	answerError bool
	answerReady chan struct{}
	answerSet   bool
	polling     bool
}

type broker struct {
	config         Config
	authority      string
	enrollmentHash [sha256.Size]byte

	mu      sync.Mutex
	invites map[string]*invitation
	hosts   map[string]*invitation
	tickets map[string]*invitation

	claimsFrom   map[netip.Prefix]int
	claimCount   int
	claimStarted time.Time
}

// New creates the HTTP handler. Origin is the exact public browser origin,
// including a non-default port when used. assets contains index.html at its root.
func New(config Config, assets fs.FS) (http.Handler, error) {
	origin, err := url.Parse(config.Origin)
	if err != nil || origin.Host == "" || origin.User != nil || origin.Opaque != "" ||
		(origin.Scheme != "http" && origin.Scheme != "https") || origin.Path != "" ||
		origin.RawQuery != "" || origin.ForceQuery || origin.Fragment != "" {
		return nil, errors.New("origin must be http(s)://host[:port], with no path")
	}
	origin.Host = canonicalAuthority(origin.Host, origin.Scheme)
	config.Origin = origin.String()
	if !validSecret(config.EnrollmentKey) {
		return nil, errors.New("REMOTE_INPUT_ENROLLMENT_KEY must contain at least 24 printable non-space characters")
	}
	if err := validateICEURLs(config.STUNURLs, "stun", "stuns"); err != nil {
		return nil, err
	}
	if err := validateICEURLs(config.TURNURLs, "turn", "turns"); err != nil {
		return nil, err
	}
	if len(config.TURNURLs) > 0 && !validSecret(config.TURNSecret) {
		return nil, errors.New("TURN URLs require REMOTE_INPUT_TURN_SECRET with at least 24 printable non-space characters")
	}
	b := &broker{
		config: config, authority: origin.Host,
		enrollmentHash: sha256.Sum256([]byte(config.EnrollmentKey)),
		invites:        make(map[string]*invitation),
		hosts:          make(map[string]*invitation),
		tickets:        make(map[string]*invitation),
	}
	b.config.EnrollmentKey = ""
	mux := http.NewServeMux()
	mux.HandleFunc("GET /api/info", func(w http.ResponseWriter, _ *http.Request) {
		writeJSON(w, map[string]bool{"rendezvous": true})
	})
	mux.HandleFunc("POST /api/relay/register", b.register)
	mux.HandleFunc("POST /api/relay/claim", b.claim)
	mux.HandleFunc("POST /api/relay/offer", b.offer)
	mux.HandleFunc("POST /api/relay/poll", b.poll)
	mux.HandleFunc("POST /api/relay/answer", b.answer)
	mux.HandleFunc("POST /api/relay/revoke", b.revoke)
	if assets != nil {
		mux.Handle("GET /", http.FileServerFS(assets))
	}
	active := make(chan struct{}, 3*maxInvites)
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		h := w.Header()
		h.Set("Cache-Control", "no-store")
		h.Set("Referrer-Policy", "no-referrer")
		h.Set("X-Content-Type-Options", "nosniff")
		h.Set("Content-Security-Policy", "default-src 'self'; media-src 'self' blob:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'")
		if origin.Scheme == "https" {
			h.Set("Strict-Transport-Security", "max-age=86400")
		}
		if !strings.EqualFold(canonicalAuthority(r.Host, origin.Scheme), b.authority) {
			http.Error(w, "unexpected rendezvous host", http.StatusMisdirectedRequest)
			return
		}
		if requestOrigin := r.Header.Get("Origin"); requestOrigin != "" && requestOrigin != b.config.Origin {
			http.Error(w, "origin does not match rendezvous origin", http.StatusForbidden)
			return
		}
		select {
		case active <- struct{}{}:
			defer func() { <-active }()
		default:
			http.Error(w, "rendezvous is busy", http.StatusServiceUnavailable)
			return
		}
		mux.ServeHTTP(w, r)
	}), nil
}

func canonicalAuthority(authority, scheme string) string {
	_, port, err := net.SplitHostPort(authority)
	if err == nil && ((scheme == "https" && port == "443") || (scheme == "http" && port == "80")) {
		return strings.TrimSuffix(authority, ":"+port)
	}
	return authority
}

func validSecret(secret string) bool {
	if len(secret) < 24 || len(secret) > 256 {
		return false
	}
	for _, char := range secret {
		if char < '!' || char > '~' {
			return false
		}
	}
	return true
}

func validateICEURLs(urls []string, plain, secure string) error {
	if len(urls) > 8 {
		return errors.New("at most eight ICE URLs per service are supported")
	}
	for _, value := range urls {
		u, err := url.Parse(value)
		if err != nil || len(value) > 256 || (u.Scheme != plain && u.Scheme != secure) ||
			u.Opaque == "" || u.User != nil || strings.ContainsAny(u.Opaque, "@/ \t\r\n") || u.Fragment != "" {
			return fmt.Errorf("invalid %s ICE URL", plain)
		}
	}
	return nil
}

func secretToken() (string, error) {
	var buf [tokenBytes]byte
	if _, err := rand.Read(buf[:]); err != nil {
		return "", err
	}
	return base64.RawURLEncoding.EncodeToString(buf[:]), nil
}

func inviteCode() (string, error) {
	var buf [inviteChars]byte
	if _, err := rand.Read(buf[:]); err != nil {
		return "", err
	}
	for i, value := range buf {
		buf[i] = inviteAlphabet[value&31]
	}
	return string(buf[:]), nil
}

func normalizeInvite(value string) string {
	value = strings.ToUpper(strings.TrimSpace(value))
	if len(value) == 14 && value[4] == '-' && value[9] == '-' {
		value = value[:4] + value[5:9] + value[10:]
	}
	if len(value) != inviteChars {
		return ""
	}
	for _, char := range value {
		if !strings.ContainsRune(inviteAlphabet, char) {
			return ""
		}
	}
	return value
}

func requestIP(r *http.Request) netip.Addr {
	host, _, err := net.SplitHostPort(r.RemoteAddr)
	if err != nil {
		return netip.Addr{}
	}
	addr, _ := netip.ParseAddr(host)
	return addr.Unmap()
}

func bearer(r *http.Request) string {
	value, ok := strings.CutPrefix(r.Header.Get("Authorization"), "Bearer ")
	if !ok || len(value) > 256 {
		return ""
	}
	return value
}

func decodeJSON(w http.ResponseWriter, r *http.Request, max int64, target any) bool {
	typeName, _, _ := mime.ParseMediaType(r.Header.Get("Content-Type"))
	if typeName != "application/json" {
		http.Error(w, "expected application/json", http.StatusUnsupportedMediaType)
		return false
	}
	if r.ContentLength > max {
		http.Error(w, "request body too large", http.StatusRequestEntityTooLarge)
		return false
	}
	r.Body = http.MaxBytesReader(w, r.Body, max)
	decoder := json.NewDecoder(r.Body)
	decoder.DisallowUnknownFields()
	err := decoder.Decode(target)
	if err == nil {
		err = decoder.Decode(new(any))
		if err == io.EOF {
			return true
		}
	}
	var tooLarge *http.MaxBytesError
	if errors.As(err, &tooLarge) {
		http.Error(w, "request body too large", http.StatusRequestEntityTooLarge)
	} else {
		http.Error(w, "invalid JSON request", http.StatusBadRequest)
	}
	return false
}

func writeJSON(w http.ResponseWriter, payload any) {
	w.Header().Set("Content-Type", "application/json")
	_ = json.NewEncoder(w).Encode(payload)
}

func (b *broker) removeLocked(invite *invitation) {
	if b.hosts[invite.hostToken] != invite {
		return
	}
	delete(b.hosts, invite.hostToken)
	if b.invites[invite.code] == invite {
		delete(b.invites, invite.code)
	}
	if b.tickets[invite.ticket] == invite {
		delete(b.tickets, invite.ticket)
	}
	close(invite.dead)
}

func (b *broker) liveLocked(invite *invitation, now time.Time) bool {
	if invite == nil || b.hosts[invite.hostToken] != invite {
		return false
	}
	if !now.Before(invite.expires) {
		b.removeLocked(invite)
		return false
	}
	return true
}

func (b *broker) register(w http.ResponseWriter, r *http.Request) {
	provided := sha256.Sum256([]byte(bearer(r)))
	if subtle.ConstantTimeCompare(provided[:], b.enrollmentHash[:]) != 1 {
		http.Error(w, "invalid host enrollment key", http.StatusUnauthorized)
		return
	}
	var info HostInfo
	if !decodeJSON(w, r, 1024, &info) {
		return
	}
	now := time.Now()
	b.mu.Lock()
	for _, invite := range b.hosts {
		b.liveLocked(invite, now)
	}
	if len(b.hosts) >= maxInvites {
		b.mu.Unlock()
		http.Error(w, "rendezvous is full", http.StatusServiceUnavailable)
		return
	}
	code, err := inviteCode()
	if err != nil || b.invites[code] != nil {
		b.mu.Unlock()
		http.Error(w, "could not generate invitation; retry", http.StatusServiceUnavailable)
		return
	}
	token, err := secretToken()
	if err != nil || b.hosts[token] != nil {
		b.mu.Unlock()
		http.Error(w, "could not register host; retry", http.StatusServiceUnavailable)
		return
	}
	invite := &invitation{
		code: code, hostToken: token, info: info, expires: now.Add(inviteTTL),
		dead: make(chan struct{}), offerReady: make(chan struct{}), answerReady: make(chan struct{}),
	}
	b.invites[code], b.hosts[token] = invite, invite
	expiresAt := invite.expires.Unix()
	b.mu.Unlock()
	writeJSON(w, Registration{
		Invite: code[:4] + "-" + code[4:8] + "-" + code[8:], HostToken: token, ExpiresAt: expiresAt,
	})
}

func (b *broker) allowClaimLocked(ip netip.Addr, now time.Time) bool {
	if !ip.IsValid() {
		return false
	}
	if now.Sub(b.claimStarted) >= time.Minute {
		b.claimsFrom = make(map[netip.Prefix]int)
		b.claimCount, b.claimStarted = 0, now
	}
	bits := 64
	if ip.Is4() {
		bits = 32
	}
	source := netip.PrefixFrom(ip, bits).Masked()
	if b.claimCount >= claimGlobalPerMinute || b.claimsFrom[source] >= claimSourcePerMinute {
		return false
	}
	b.claimCount++
	b.claimsFrom[source]++
	return true
}

func (b *broker) claim(w http.ResponseWriter, r *http.Request) {
	ip := requestIP(r)
	b.mu.Lock()
	allowed := b.allowClaimLocked(ip, time.Now())
	b.mu.Unlock()
	if !allowed {
		w.Header().Set("Retry-After", "60")
		http.Error(w, "too many pairing attempts; wait one minute", http.StatusTooManyRequests)
		return
	}
	var payload struct {
		Invite string `json:"invite"`
	}
	if !decodeJSON(w, r, 1024, &payload) {
		return
	}
	now := time.Now()
	b.mu.Lock()
	invite := b.invites[normalizeInvite(payload.Invite)]
	if !b.liveLocked(invite, now) {
		b.mu.Unlock()
		http.Error(w, "invitation expired or already used", http.StatusGone)
		return
	}
	ticket, err := secretToken()
	if err != nil || b.tickets[ticket] != nil {
		b.mu.Unlock()
		http.Error(w, "could not claim invitation; retry", http.StatusServiceUnavailable)
		return
	}
	delete(b.invites, invite.code)
	invite.ticket, invite.clientIP, invite.expires = ticket, ip, now.Add(handshakeTTL)
	b.tickets[ticket] = invite
	b.mu.Unlock()
	writeJSON(w, Claim{HostInfo: invite.info, Ticket: ticket, ICEServers: b.iceServers(ticket, now)})
}

func (b *broker) iceServers(principal string, now time.Time) []ICEServer {
	servers := make([]ICEServer, 0, 2)
	if len(b.config.STUNURLs) > 0 {
		servers = append(servers, ICEServer{URLs: b.config.STUNURLs})
	}
	if len(b.config.TURNURLs) > 0 {
		// coturn's TURN REST mechanism uses an expiration timestamp and an
		// opaque per-side principal, signed using HMAC-SHA1.
		id := sha256.Sum256([]byte(principal))
		username := strconv.FormatInt(now.Add(turnTTL).Unix(), 10) + ":" + base64.RawURLEncoding.EncodeToString(id[:12])
		mac := hmac.New(sha1.New, []byte(b.config.TURNSecret))
		_, _ = mac.Write([]byte(username))
		servers = append(servers, ICEServer{
			URLs: b.config.TURNURLs, Username: username, Credential: base64.StdEncoding.EncodeToString(mac.Sum(nil)),
		})
	}
	return servers
}

func validDescription(description Description, want string) bool {
	return description.Type == want && description.SDP != "" && len(description.SDP) <= maxSDP
}

func (b *broker) offer(w http.ResponseWriter, r *http.Request) {
	var offer Description
	if !decodeJSON(w, r, maxMessage, &offer) {
		return
	}
	if !validDescription(offer, "offer") {
		http.Error(w, "invalid offer", http.StatusBadRequest)
		return
	}
	b.mu.Lock()
	invite := b.tickets[bearer(r)]
	now := time.Now()
	if !b.liveLocked(invite, now) || requestIP(r) != invite.clientIP {
		b.mu.Unlock()
		http.Error(w, "pairing ticket expired or invalid", http.StatusGone)
		return
	}
	if invite.offer.SDP != "" {
		b.mu.Unlock()
		http.Error(w, "pairing ticket already submitted an offer", http.StatusConflict)
		return
	}
	invite.offer = offer
	close(invite.offerReady)
	wait := min(offerWait, invite.expires.Sub(now))
	b.mu.Unlock()
	defer func() {
		b.mu.Lock()
		b.removeLocked(invite)
		b.mu.Unlock()
	}()
	ctx, cancel := context.WithTimeout(r.Context(), wait)
	defer cancel()
	select {
	case <-invite.answerReady:
		if invite.answerError {
			http.Error(w, "Windows host could not establish the session", http.StatusUnprocessableEntity)
			return
		}
		writeJSON(w, invite.answer)
	case <-invite.dead:
		http.Error(w, "host closed the invitation", http.StatusGone)
	case <-ctx.Done():
		if r.Context().Err() == nil {
			http.Error(w, "Windows host did not answer in time", http.StatusGatewayTimeout)
		}
	}
}

func (b *broker) poll(w http.ResponseWriter, r *http.Request) {
	if r.ContentLength != 0 {
		http.Error(w, "poll expects an empty body", http.StatusBadRequest)
		return
	}
	b.mu.Lock()
	invite := b.hosts[bearer(r)]
	now := time.Now()
	if !b.liveLocked(invite, now) {
		b.mu.Unlock()
		http.Error(w, "host invitation expired", http.StatusGone)
		return
	}
	if invite.polling || invite.answerSet {
		b.mu.Unlock()
		http.Error(w, "host already has a poll or answered this offer", http.StatusConflict)
		return
	}
	invite.polling = true
	wait := min(pollWait, invite.expires.Sub(now))
	b.mu.Unlock()
	defer func() {
		b.mu.Lock()
		invite.polling = false
		b.mu.Unlock()
	}()
	ctx, cancel := context.WithTimeout(r.Context(), wait)
	defer cancel()
	select {
	case <-invite.offerReady:
		b.mu.Lock()
		alive := b.liveLocked(invite, time.Now())
		b.mu.Unlock()
		if !alive {
			http.Error(w, "host invitation expired", http.StatusGone)
			return
		}
		writeJSON(w, PendingOffer{Offer: invite.offer, ICEServers: b.iceServers(invite.hostToken, time.Now())})
	case <-invite.dead:
		http.Error(w, "host invitation expired", http.StatusGone)
	case <-ctx.Done():
		if r.Context().Err() != nil {
			return
		}
		b.mu.Lock()
		alive := b.liveLocked(invite, time.Now())
		b.mu.Unlock()
		if !alive {
			http.Error(w, "host invitation expired", http.StatusGone)
			return
		}
		w.WriteHeader(http.StatusNoContent)
	}
}

func (b *broker) answer(w http.ResponseWriter, r *http.Request) {
	var reply struct {
		Description
		Error string `json:"error"`
	}
	if !decodeJSON(w, r, maxMessage, &reply) {
		return
	}
	valid := validDescription(reply.Description, "answer") && reply.Error == ""
	failed := reply.Error != "" && len(reply.Error) <= 128 && reply.Description == (Description{})
	if !valid && !failed {
		http.Error(w, "invalid answer", http.StatusBadRequest)
		return
	}
	b.mu.Lock()
	defer b.mu.Unlock()
	invite := b.hosts[bearer(r)]
	if !b.liveLocked(invite, time.Now()) {
		http.Error(w, "host invitation expired", http.StatusGone)
		return
	}
	if invite.offer.SDP == "" || invite.answerSet {
		http.Error(w, "no unanswered offer", http.StatusConflict)
		return
	}
	invite.answer, invite.answerError, invite.answerSet = reply.Description, failed, true
	close(invite.answerReady)
	w.WriteHeader(http.StatusNoContent)
}

func (b *broker) revoke(w http.ResponseWriter, r *http.Request) {
	if r.ContentLength != 0 {
		http.Error(w, "revoke expects an empty body", http.StatusBadRequest)
		return
	}
	b.mu.Lock()
	defer b.mu.Unlock()
	if invite := b.hosts[bearer(r)]; invite != nil {
		b.removeLocked(invite)
	}
	w.WriteHeader(http.StatusNoContent)
}
