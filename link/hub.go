// SPDX-License-Identifier: MIT
package link

import (
	"context"
	"crypto/ed25519"
	"crypto/tls"
	"encoding/hex"
	"encoding/json"
	"errors"
	"github.com/coder/websocket"
	"github.com/pion/logging"
	"github.com/pion/turn/v5"
	"golang.org/x/time/rate"
	"io"
	"log"
	"net"
	"net/http"
	"os"
	"path/filepath"
	"strconv"
	"sync"
	"time"
)

type Config struct {
	Endpoint string            `json:"endpoint"`
	Seed     []byte            `json:"seed"`
	Owner    string            `json:"owner"`
	Members  map[string]string `json:"members"`
}

func NewConfig(endpoint, owner string) (Config, error) {
	cfg := Config{endpoint, NewSeed(), owner, map[string]string{owner: "Owner"}}
	_, e := cfg.Profile()
	return cfg, e
}
func (cfg Config) Profile() (Profile, error) {
	d, e := NewID(cfg.Seed)
	if e != nil || !idPattern.MatchString(cfg.Owner) || len(cfg.Members) == 0 || cfg.Members[cfg.Owner] == "" {
		return Profile{}, errors.New("invalid server configuration")
	}
	p := Profile{cfg.Endpoint, d.Cert.Certificate[0], false}
	_, _, e = p.Address()
	return p, e
}
func (cfg Config) Save(file string) error {
	b, e := json.Marshal(cfg)
	if e != nil {
		return e
	}
	f, e := os.CreateTemp(filepath.Dir(file), ".moonlink-")
	if e != nil {
		return e
	}
	defer os.Remove(f.Name())
	if _, e = f.Write(b); e == nil {
		e = f.Sync()
	}
	if err := f.Close(); e == nil {
		e = err
	}
	if e != nil {
		return e
	}
	return os.Rename(f.Name(), file)
}
func ReadConfig(file string) (Config, error) {
	var cfg Config
	b, e := os.ReadFile(file)
	if e != nil {
		return cfg, e
	}
	if e = json.Unmarshal(b, &cfg); e != nil {
		return cfg, e
	}
	_, e = cfg.Profile()
	return cfg, e
}

type member struct {
	*wire
	out                 chan Message
	peer                Peer
	requested           bool
	target              *member
	sid                 string
	initiator, approved bool
	ip                  string
}

// Serialize signaling per client without waiting on a slow Internet socket
// under the directory lock. Never queue desktop frames here.
func (m *member) publish(msg Message) {
	select {
	case m.out <- msg:
	case <-m.ctx.Done():
	default:
		go m.c.CloseNow()
	}
}
func (m *member) writer() {
	for {
		select {
		case <-m.ctx.Done():
			return
		case msg := <-m.out:
			if m.send(msg) != nil {
				m.c.CloseNow()
				return
			}
		}
	}
}

type Hub struct {
	mu         sync.Mutex
	cfg        Config
	path       string
	profile    Profile
	all        map[string]*member
	server     *http.Server
	turn       *turn.Server
	secret     string
	slots      chan struct{}
	joins      *rate.Limiter
	relayBytes uint64
}

func quietLogger() *logging.DefaultLoggerFactory {
	l := logging.NewDefaultLoggerFactory()
	l.Writer = io.Discard
	return l
}
func (h *Hub) RelayBytes() uint64 { h.mu.Lock(); defer h.mu.Unlock(); return h.relayBytes }
func (h *Hub) Close() {
	h.server.Close()
	h.mu.Lock()
	defer h.mu.Unlock()
	for _, c := range h.all {
		go c.c.CloseNow()
	}
	if h.turn != nil {
		go h.turn.Close()
	}
}
func RunHub(cfg Config, file, bind string) (*Hub, error) {
	return runHub(cfg, file, bind, true)
}

// RunGateway accepts only a local reverse proxy. No public listener, STUN,
// TURN service or UDP allocations are created on this deployment.
func RunGateway(cfg Config, file string) (*Hub, error) {
	return runHub(cfg, file, "127.0.0.1", false)
}
func runHub(cfg Config, file, bind string, udpEnabled bool) (*Hub, error) {
	p, e := cfg.Profile()
	if e != nil {
		return nil, e
	}
	ip, port, _ := p.Address()
	id, _ := NewID(cfg.Seed)
	a := net.JoinHostPort(bind, strconv.Itoa(port))
	t, e := net.Listen("tcp4", a)
	if e != nil {
		return nil, e
	}
	h := &Hub{cfg: cfg, path: file, profile: p, all: map[string]*member{}, secret: randomID() + randomID(), slots: make(chan struct{}, 48), joins: rate.NewLimiter(5, 20)}
	if udpEnabled {
		udp, e := net.ListenPacket("udp4", a)
		if e != nil {
			t.Close()
			return nil, e
		}
		if conn, ok := udp.(*net.UDPConn); ok {
			conn.SetReadBuffer(4 << 20)
			conn.SetWriteBuffer(4 << 20)
		}
		logger := quietLogger()
		permit := func(addr net.Addr, peer net.IP) bool {
			// Do not provide a relay to third-party addresses or private networks.
			h.mu.Lock()
			defer h.mu.Unlock()
			from, _, err := net.SplitHostPort(addr.String())
			if err != nil {
				return false
			}
			for _, c := range h.all {
				if c.ip == from && c.approved && c.target != nil && (peer.String() == c.target.ip || peer.String() == ip) {
					return true
				}
			}
			return false
		}
		alloc := &turn.RelayAddressGeneratorPortRange{RelayAddress: net.ParseIP(ip), Address: bind, MinPort: 40500, MaxPort: 40519, MaxRetries: 25}
		h.turn, e = turn.NewServer(turn.ServerConfig{
			Realm: "moonlink", LoggerFactory: logger, AuthHandler: turn.LongTermTURNRESTAuthHandler(h.secret, logger.NewLogger("turn")),
			PacketConnConfigs: []turn.PacketConnConfig{{PacketConn: udp, RelayAddressGenerator: alloc, PermissionHandler: permit}},
		})
		if e != nil {
			t.Close()
			udp.Close()
			return nil, e
		}
	}
	mux := http.NewServeMux()
	mux.HandleFunc("/v1", h.serve)
	mux.HandleFunc("/health", func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Cache-Control", "no-store")
		io.WriteString(w, "MoonLink online\n")
	})
	h.server = &http.Server{Handler: mux, ReadHeaderTimeout: 6 * time.Second, IdleTimeout: 25 * time.Second, MaxHeaderBytes: 8192, ErrorLog: log.New(io.Discard, "", 0)}
	listener := tls.NewListener(t, &tls.Config{Certificates: []tls.Certificate{id.Cert}, MinVersion: tls.VersionTLS13, NextProtos: []string{"http/1.1"}})
	go h.server.Serve(listener)
	return h, nil
}
func (h *Hub) serve(w http.ResponseWriter, r *http.Request) {
	if r.Header.Get("Origin") != "" || r.Method != "GET" || !h.joins.Allow() {
		http.Error(w, "unavailable", 429)
		return
	}
	select {
	case h.slots <- struct{}{}:
		defer func() { <-h.slots }()
	default:
		http.Error(w, "busy", 503)
		return
	}
	c, e := websocket.Accept(w, r, nil)
	if e != nil {
		return
	}
	defer c.CloseNow()
	ctx, cancel := context.WithCancel(r.Context())
	defer cancel()
	ip, _, _ := net.SplitHostPort(r.RemoteAddr)
	if ip == "127.0.0.1" {
		if forwarded := net.ParseIP(r.Header.Get("X-MoonLink-IP")); forwarded != nil && forwarded.IsGlobalUnicast() && !forwarded.IsPrivate() {
			ip = forwarded.String()
		}
	}
	m := &member{wire: newWire(ctx, c), ip: ip, out: make(chan Message, 64)}
	nonce := randomID() + randomID()
	challenge := r.Header.Get("X-MoonLink-Challenge")
	if !idPattern.MatchString(challenge) {
		return
	}
	sig := ed25519.Sign(ed25519.NewKeyFromSeed(h.cfg.Seed), []byte("MoonLink server v1:"+challenge+":"+nonce))
	if m.send(Message{Kind: "challenge", Nonce: nonce, Signature: sig}) != nil {
		return
	}
	var hello Message
	if m.readFirst(&hello) != nil || hello.Kind != "login" {
		return
	}
	_, pub, e := parseCert(hello.Certificate)
	if e != nil || !ed25519.Verify(pub, proof(nonce), hello.Signature) {
		return
	}
	id := idFor(pub)
	m.peer = Peer{ID: id, Name: cleanName(hello.Name), Cert: hello.Certificate, Online: true}
	h.mu.Lock()
	if h.all[id] != nil {
		h.mu.Unlock()
		m.send(Message{Kind: "duplicate"})
		return
	}
	go m.writer()
	h.all[id] = m
	_, known := h.cfg.Members[id]
	if known {
		h.broadcast()
	} else {
		m.publish(Message{Kind: "unregistered"})
	}
	h.mu.Unlock()
	defer func() {
		h.mu.Lock()
		defer h.mu.Unlock()
		if h.all[id] == m {
			h.disconnect(m, "closed")
			delete(h.all, id)
			if m.requested || h.cfg.Members[id] != "" {
				h.broadcast()
			}
		}
	}()
	go m.keepalive()
	limit := rate.NewLimiter(10, 52)
	bandwidth := rate.NewLimiter(rate.Limit(70000000), 4<<20)
	for {
		typ, b, e := c.Read(ctx)
		if e != nil {
			return
		}
		if typ == websocket.MessageBinary {
			if len(b) < 17 || len(b) > 1450 || !bandwidth.AllowN(time.Now(), len(b)) {
				return
			}
			h.mu.Lock()
			dest := m.target
			if !m.approved || m.sid != hex.EncodeToString(b[:16]) || dest == nil {
				h.mu.Unlock()
				continue
			}
			h.relayBytes += uint64(len(b))
			h.mu.Unlock()
			if dest.write(websocket.MessageBinary, b) != nil {
				return
			}
			continue
		}
		var msg Message
		if !limit.Allow() || len(b) > 24000 || json.Unmarshal(b, &msg) != nil {
			return
		}
		h.mu.Lock()
		h.handle(m, msg)
		h.mu.Unlock()
	}
}
func (h *Hub) broadcast() {
	var peers, waiting []Peer
	for id, n := range h.cfg.Members {
		p := Peer{ID: id, Name: n}
		if m := h.all[id]; m != nil {
			p = m.peer
		}
		peers = append(peers, p)
	}
	for id, m := range h.all {
		if h.cfg.Members[id] == "" && m.requested {
			waiting = append(waiting, m.peer)
		}
	}
	for id, m := range h.all {
		if h.cfg.Members[id] == "" {
			continue
		}
		data := Message{Kind: "roster", Members: peers, Owner: id == h.cfg.Owner}
		if data.Owner {
			data.Waiting = waiting
		}
		m.publish(data)
	}
}
func (h *Hub) disconnect(m *member, why string) {
	if m.target == nil {
		return
	}
	other := m.target
	for _, p := range []*member{m, other} {
		sid := p.sid
		p.sid = ""
		p.approved = false
		p.initiator = false
		p.target = nil
		p.publish(Message{Kind: why, SID: sid})
	}
}
func (h *Hub) handle(m *member, msg Message) {
	id := m.peer.ID
	target := h.all[msg.Peer]
	if h.cfg.Members[id] == "" {
		if msg.Kind == "requestJoin" && !m.requested {
			m.requested = true
			m.publish(Message{Kind: "pending"})
			h.broadcast()
		}
		return
	}
	switch msg.Kind {
	case "heartbeat":
		return
	case "memberAdd", "memberReject", "memberRemove":
		if id != h.cfg.Owner || msg.Peer == id || !idPattern.MatchString(msg.Peer) {
			return
		}
		old := h.cfg.Members[msg.Peer]
		if msg.Kind == "memberRemove" {
			if old == "" {
				return
			}
			delete(h.cfg.Members, msg.Peer)
		} else {
			if target == nil || !target.requested || old != "" {
				return
			}
			if msg.Kind == "memberAdd" {
				if len(h.cfg.Members) >= 24 {
					m.publish(Message{Kind: "memberLimit"})
					return
				}
				h.cfg.Members[msg.Peer] = target.peer.Name
			}
		}
		if h.path != "" && h.cfg.Save(h.path) != nil {
			if old == "" {
				delete(h.cfg.Members, msg.Peer)
			} else {
				h.cfg.Members[msg.Peer] = old
			}
			m.publish(Message{Kind: "saveFailed"})
			return
		}
		if target != nil {
			target.requested = false
			if msg.Kind != "memberAdd" {
				h.disconnect(target, "closed")
				target.peer.Ready = false
				target.publish(Message{Kind: "rejected"})
			}
		}
		h.broadcast()
	case "ready":
		if m.peer.Ready == msg.Ready {
			return
		}
		m.peer.Ready = msg.Ready
		if !msg.Ready && m.target != nil && !m.initiator {
			h.disconnect(m, "closed")
		}
		h.broadcast()
	case "connect":
		if !tagPattern.MatchString(msg.SID) {
			return
		}
		if target == nil || target == m || h.cfg.Members[msg.Peer] == "" || !target.peer.Ready {
			m.publish(Message{Kind: "notReady", SID: msg.SID})
			return
		}
		if target.target != nil || m.target != nil {
			m.publish(Message{Kind: "busy", SID: msg.SID})
			return
		}
		m.target = target
		target.target = m
		m.sid = msg.SID
		target.sid = msg.SID
		m.initiator = true
		target.publish(Message{Kind: "request", SID: msg.SID, Peer: id, Policy: validPolicy(msg.Policy), Known: msg.Known})
	case "accept":
		if m.target == nil || m.initiator || m.approved || m.sid != msg.SID {
			return
		}
		for _, p := range []*member{m, m.target} {
			p.approved = true
			ticket := &Ticket{}
			if h.turn != nil {
				ticket.User, ticket.Password, _ = turn.GenerateLongTermTURNRESTCredentials(h.secret, p.peer.ID, 4*time.Hour)
			}
			p.publish(Message{Kind: "accepted", SID: m.sid, Peer: p.target.peer.ID, Turn: ticket, Known: msg.Known})
		}
	case "ice", "fallback":
		if m.target != nil && m.sid == msg.SID && m.approved {
			m.target.publish(Message{Kind: msg.Kind, Peer: id, SID: m.sid, Desc: msg.Desc})
		}
	case "stop", "deny":
		if m.target != nil && m.sid == msg.SID {
			if msg.Kind == "deny" {
				h.disconnect(m, "denied")
			} else {
				h.disconnect(m, "closed")
			}
		}
	}
}
