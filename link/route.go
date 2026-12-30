// SPDX-License-Identifier: MIT
package link

import (
	"bytes"
	"context"
	"errors"
	"github.com/coder/websocket"
	"github.com/pion/ice/v4"
	"github.com/pion/stun/v4"
	"github.com/pion/transport/v5/packetio"
	"github.com/quic-go/quic-go"
	"io"
	"net"
	"strings"
	"sync"
	"sync/atomic"
	"time"
)

type packetSlot struct {
	mu sync.RWMutex
	pc *paths
}

func (p *packetSlot) set(v *paths) { p.mu.Lock(); p.pc = v; p.mu.Unlock() }
func (p *packetSlot) clear()       { p.set(nil) }
func (p *packetSlot) feed(b []byte) {
	p.mu.RLock()
	defer p.mu.RUnlock()
	if len(b) <= 16 || len(b) > 1450 || p.pc == nil || !bytes.Equal(p.pc.tag, b[:16]) {
		return
	}
	p.pc.in.Write(b[16:], nil)
}

// Expose a single virtual peer to QUIC even when ICE renominates a better pair
// or the UDP route becomes unavailable. The gateway only sees QUIC ciphertext.
type paths struct {
	ctx      context.Context
	w        *wire
	sid      string
	tag      []byte
	in       *packetio.Buffer
	mu       sync.RWMutex
	udp      *ice.Conn
	agent    *ice.Agent
	fallback chan struct{}
	once     sync.Once
	closed   atomic.Bool
}

func (p *paths) relay(tell bool) {
	p.once.Do(func() {
		close(p.fallback)
		if tell {
			go p.w.send(Message{Kind: "fallback", SID: p.sid})
		}
	})
}
func (p *paths) route() string {
	select {
	case <-p.fallback:
		return "https"
	default:
	}
	p.mu.RLock()
	a := p.agent
	p.mu.RUnlock()
	if a != nil {
		pair, e := a.GetSelectedCandidatePair()
		if e == nil && pair != nil {
			if pair.Local.Type() == ice.CandidateTypeRelay || pair.Remote.Type() == ice.CandidateTypeRelay {
				return "turn"
			}
			if pair.Local.Type() == ice.CandidateTypeHost && pair.Remote.Type() == ice.CandidateTypeHost {
				return "direct"
			}
			return "p2p"
		}
	}
	return "checking"
}
func (p *paths) LocalAddr() net.Addr { return &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: 15000} }
func (p *paths) peerAddr() net.Addr  { return &net.UDPAddr{IP: net.IPv4(127, 0, 0, 2), Port: 15001} }
func (p *paths) ReadFrom(b []byte) (int, net.Addr, error) {
	n, _, e := p.in.Read(b, nil)
	if errors.Is(e, io.EOF) {
		return 0, nil, net.ErrClosed
	}
	return n, p.peerAddr(), e
}
func (p *paths) WriteTo(b []byte, _ net.Addr) (int, error) {
	if p.ctx.Err() != nil || p.closed.Load() {
		return 0, net.ErrClosed
	}
	select {
	case <-p.fallback:
		body := make([]byte, 16+len(b))
		copy(body, p.tag)
		copy(body[16:], b)
		if err := p.w.write(websocket.MessageBinary, body); err != nil {
			return 0, err
		}
		return len(b), nil
	default:
		p.mu.RLock()
		c := p.udp
		p.mu.RUnlock()
		if c != nil {
			n, err := c.Write(b)
			if err == nil {
				return n, nil
			}
		}
		p.relay(true)
		return p.WriteTo(b, nil)
	}
}
func (p *paths) SetDeadline(t time.Time) error      { return p.in.SetReadDeadline(t) }
func (p *paths) SetReadDeadline(t time.Time) error  { return p.in.SetReadDeadline(t) }
func (p *paths) SetWriteDeadline(t time.Time) error { return nil }
func (p *paths) Close() error {
	if !p.closed.Swap(true) {
		p.in.Close()
		p.mu.RLock()
		a := p.agent
		p.mu.RUnlock()
		if a != nil {
			a.Close()
		}
	}
	return nil
}
func (p *paths) readUDP(c *ice.Conn) {
	b := make([]byte, 2048)
	for {
		n, err := c.Read(b)
		if err != nil {
			if p.ctx.Err() == nil && !p.closed.Load() {
				p.relay(true)
			}
			return
		}
		p.in.Write(b[:n], nil)
	}
}
func viable(ip net.IP, localTest bool) bool {
	v := ip.To4()
	if len(v) != 4 {
		return false
	}
	if ip.IsLoopback() {
		return localTest
	}
	// Do not accidentally treat another overlay (including Tailscale) as a NAT traversal success.
	return ip.IsGlobalUnicast() && !ip.IsLinkLocalUnicast() && !(v[0] == 100 && v[1] >= 64 && v[1] <= 127)
}

type session struct {
	node                              Node
	other                             Peer
	sid, policy                       string
	host, allowed, started, up, known bool
	born                              time.Time
	ctx                               context.Context
	cancel                            context.CancelFunc
	pc                                *paths
	events                            chan<- Event
	remote                            chan Desc
	pin                               chan string
}

func newSession(parent context.Context, n Node, p Peer, sid string, host bool, policy string, w *wire, events chan<- Event) *session {
	ctx, cancel := context.WithCancel(parent)
	pc := &paths{ctx: ctx, w: w, sid: sid, tag: decodeTag(sid), in: packetio.NewBuffer(), fallback: make(chan struct{})}
	pc.in.SetLimitSize(4 << 20)
	pc.in.SetLimitCount(4096)
	return &session{node: n, other: p, sid: sid, host: host, policy: policy, born: time.Now(), ctx: ctx, cancel: cancel, pc: pc, events: events, remote: make(chan Desc, 20), pin: make(chan string, 1)}
}
func (s *session) event(e Event) {
	e.SID = s.sid
	e.Peer = s.other.ID
	e.Host = s.host
	e.Name = s.other.Name
	select {
	case s.events <- e:
	case <-s.ctx.Done():
	}
}

// Public STUN may be used only for Binding requests in HTTPS deployments.
func PublicSTUN() []string {
	return []string{"stun.cloudflare.com:3478", "stun.miwifi.com:3478"}
}
func (s *session) ice(ticket Ticket) error {
	ip, port, _ := s.node.Profile.Address()
	urls := []*stun.URI{
		{Scheme: stun.SchemeTypeSTUN, Host: ip, Port: port, Proto: stun.ProtoTypeUDP},
		{Scheme: stun.SchemeTypeTURN, Host: ip, Port: port, Proto: stun.ProtoTypeUDP, Username: ticket.User, Password: ticket.Password},
	}
	test := s.node.LoopbackTest
	if ticket.User == "" || ticket.Password == "" {
		if s.policy == "relay" {
			return errors.New("UDP relay unavailable")
		}
		urls = nil
	}
	if s.node.Profile.Gateway && s.policy == "auto" {
		// Binding only. No credentials, authorization, media or TURN allocations
		// are sent to public STUN servers. TURN is restricted to the selected VPS.
		for _, dst := range PublicSTUN() {
			u, err := stun.ParseURI("stun:" + dst)
			if err == nil {
				urls = append(urls, u)
			}
		}
	}
	ipLocal := net.ParseIP(ip).IsLoopback()
	filter := func(ip net.IP) bool {
		if test && ipLocal {
			return ip.IsLoopback() && ip.To4() != nil
		}
		return viable(ip, test)
	}
	opts := []ice.AgentOption{
		ice.WithNetworkTypes([]ice.NetworkType{ice.NetworkTypeUDP4}), ice.WithUrls(urls),
		ice.WithMulticastDNSMode(ice.MulticastDNSModeDisabled),
		ice.WithIPFilter(filter), ice.WithRemoteIPFilter(filter),
		ice.WithInterfaceFilter(func(n string) bool { return !strings.Contains(strings.ToLower(n), "tailscale") }),
		ice.WithLoggerFactory(quietLogger()),
		ice.WithRelayAcceptanceMinWait(1200 * time.Millisecond), ice.WithSTUNGatherTimeout(1700 * time.Millisecond),
		ice.WithDisconnectedTimeout(3300 * time.Millisecond), ice.WithFailedTimeout(8 * time.Second),
		ice.WithKeepaliveInterval(time.Second),
		ice.WithRenomination(ice.DefaultNominationValueGenerator()), ice.WithAutomaticRenomination(4 * time.Second),
	}
	if test {
		opts = append(opts, ice.WithIncludeLoopback())
	}
	if s.policy == "relay" {
		opts = append(opts, ice.WithCandidateTypes([]ice.CandidateType{ice.CandidateTypeRelay}), ice.WithUrls(urls[1:]))
	}
	a, e := ice.NewAgentWithOptions(opts...)
	if e != nil {
		return e
	}
	p := s.pc
	p.mu.Lock()
	p.agent = a
	p.mu.Unlock()
	if p.closed.Load() {
		a.Close()
		return net.ErrClosed
	}
	ctx, stop := context.WithTimeout(s.ctx, 4900*time.Millisecond)
	defer stop()
	go func() {
		select {
		case <-ctx.Done():
		case <-p.fallback:
			stop()
		}
	}()
	if e = a.OnConnectionStateChange(func(state ice.ConnectionState) {
		if state == ice.ConnectionStateDisconnected || state == ice.ConnectionStateFailed {
			p.relay(true)
		}
	}); e != nil {
		return e
	}
	frag, pwd, e := a.GetLocalUserCredentials()
	if e != nil {
		return e
	}
	notify := func(candidates ...string) error {
		return p.w.send(Message{Kind: "ice", SID: s.sid, Desc: &Desc{frag, pwd, candidates}})
	}
	if e = notify(); e != nil {
		return e
	}
	// Avoid waiting for a blocked STUN or TURN endpoint on machines already on the same LAN.
	if e = a.OnCandidate(func(c ice.Candidate) {
		if c == nil || s.ctx.Err() != nil || !advertiseCandidates() {
			return
		}
		select {
		case <-p.fallback:
			return
		default:
		}
		notify(c.Marshal())
	}); e != nil {
		return e
	}
	if e = a.GatherCandidates(); e != nil {
		return e
	}
	var desc Desc
	select {
	case desc = <-s.remote:
	case <-ctx.Done():
		return ctx.Err()
	}
	if len(desc.Frag) < 4 || len(desc.Frag) > 256 || len(desc.Pwd) < 20 || len(desc.Pwd) > 256 {
		return errors.New("invalid ICE credentials")
	}
	add := func(d Desc) {
		if d.Frag != desc.Frag || d.Pwd != desc.Pwd || len(d.Candidates) > 16 {
			return
		}
		for _, raw := range d.Candidates {
			if len(raw) > 700 {
				continue
			}
			c, e := ice.UnmarshalCandidate(raw)
			if e != nil || c.NetworkType() != ice.NetworkTypeUDP4 || c.Component() != 1 || c.Port() < 1024 || !filter(net.ParseIP(c.Address())) {
				continue
			}
			if s.policy == "relay" && c.Type() != ice.CandidateTypeRelay {
				continue
			}
			a.AddRemoteCandidate(c)
		}
	}
	add(desc)
	go func() {
		for i := 0; i < 32; i++ {
			select {
			case <-s.ctx.Done():
				return
			case <-p.fallback:
				return
			case d := <-s.remote:
				add(d)
			}
		}
	}()
	var c *ice.Conn
	if s.host {
		c, e = a.Accept(ctx, desc.Frag, desc.Pwd)
	} else {
		c, e = a.Dial(ctx, desc.Frag, desc.Pwd)
	}
	if e != nil {
		return e
	}
	p.mu.Lock()
	p.udp = c
	p.mu.Unlock()
	go p.readUDP(c)
	return nil
}
func (s *session) run(t Ticket) {
	err := s.serve(t)
	if s.ctx.Err() == nil {
		if err != nil {
			s.event(Event{Kind: "failed"})
		} else {
			s.event(Event{Kind: "closed"})
		}
	}
}
func (s *session) serve(t Ticket) error {
	p := s.pc
	defer p.Close()
	tlsConf, e := s.node.Identity.TLS(s.other.Cert, s.other.ID, s.sid, s.host)
	if e != nil {
		return e
	}
	if s.policy == "https" {
		p.relay(false)
	} else if e = s.ice(t); e != nil {
		if s.ctx.Err() != nil {
			return e
		}
		p.relay(true)
	}
	config := &quic.Config{EnableDatagrams: true, InitialPacketSize: 1200, DisablePathMTUDiscovery: true, HandshakeIdleTimeout: 7 * time.Second, MaxIdleTimeout: 14 * time.Second, KeepAlivePeriod: 2 * time.Second, MaxIncomingStreams: 24, MaxIncomingUniStreams: 1}
	ctx, finish := context.WithTimeout(s.ctx, 12*time.Second)
	defer finish()
	fallback := time.AfterFunc(3600*time.Millisecond, func() { p.relay(true) })
	var c *quic.Conn
	if s.host {
		listener, err := quic.Listen(p, tlsConf, config)
		if err != nil {
			return err
		}
		defer listener.Close()
		c, e = listener.Accept(ctx)
	} else {
		c, e = quic.Dial(ctx, p, p.peerAddr(), tlsConf, config)
	}
	fallback.Stop()
	if e != nil {
		return e
	}
	defer c.CloseWithError(0, "closed")
	b, err := openBridge(s, c)
	if err != nil {
		return err
	}
	defer b.close()
	s.event(Event{Kind: "up", IP: s.node.address(s.other.ID), Known: s.known, Route: p.route()})
	// Our TLS peer can write immediately. Publish "up" before accepting
	// the first authorization so the receiver never drops an early request.
	if s.host && !s.known {
		go b.pair()
	}
	ticker := time.NewTicker(2 * time.Second)
	defer ticker.Stop()
	sent := false
	for {
		select {
		case <-s.ctx.Done():
			return nil
		case <-c.Context().Done():
			return nil
		case <-ticker.C:
			stats := c.ConnectionStats()
			s.event(Event{Kind: "path", Route: p.route(), RTT: max(1, stats.SmoothedRTT.Milliseconds()), VideoBytes: b.videoBytes.Load()})
		case pin := <-s.pin:
			if sent || s.host || s.known || !goodPin(pin) {
				continue
			}
			sent = true
			code, e := c.OpenUniStreamSync(s.ctx)
			if e != nil {
				return e
			}
			if _, e = code.Write([]byte(pin)); e != nil {
				return e
			}
			if e = code.Close(); e != nil {
				return e
			}
		}
	}
}
