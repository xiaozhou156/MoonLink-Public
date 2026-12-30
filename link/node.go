// SPDX-License-Identifier: MIT
package link

import (
	"bytes"
	"context"
	"crypto/ed25519"
	"crypto/tls"
	"encoding/hex"
	"encoding/json"
	"errors"
	"github.com/coder/websocket"
	"net/http"
	"slices"
	"time"
)

type Node struct {
	Identity ID
	Name     string
	Profile  Profile
	// Phones run one controller per process. iOS only routes 127.0.0.1
	// without adding an interface alias. Desktop clients keep per-peer IPs.
	SingleLoopback bool
	// Set only in tests with independent loopback copies of the player and host.
	LoopbackTest bool
	TestPort     int
}
type Command struct {
	Kind   string `json:"kind"`
	Peer   string `json:"peer,omitempty"`
	SID    string `json:"sid,omitempty"`
	Ready  bool   `json:"ready,omitempty"`
	Known  bool   `json:"known,omitempty"`
	Policy string `json:"policy,omitempty"`
	Pin    string `json:"pin,omitempty"`
}
type Device struct {
	ID     string `json:"id"`
	Name   string `json:"name"`
	IP     string `json:"ip"`
	Online bool   `json:"online"`
	Ready  bool   `json:"ready"`
}
type Event struct {
	Kind       string   `json:"kind"`
	ID         string   `json:"id,omitempty"`
	Peer       string   `json:"peer,omitempty"`
	SID        string   `json:"sid,omitempty"`
	Name       string   `json:"name,omitempty"`
	Owner      bool     `json:"owner,omitempty"`
	Host       bool     `json:"host,omitempty"`
	Known      bool     `json:"known,omitempty"`
	Peers      []Device `json:"peers"`
	Waiting    []Device `json:"waiting"`
	IP         string   `json:"ip,omitempty"`
	Route      string   `json:"route,omitempty"`
	RTT        int64    `json:"rtt,omitempty"`
	VideoBytes uint64   `json:"videoBytes,omitempty"`
	Pin        string   `json:"pin,omitempty"`
}

func (n Node) clientIP(id string) string {
	if n.SingleLoopback {
		return "127.0.0.1"
	}
	return Alias(id)
}
func (n Node) address(id string) string {
	if n.LoopbackTest && n.TestPort > 1024 && n.TestPort < 65000 {
		return n.clientIP(id) + ":" + portText(n.TestPort)
	}
	return n.clientIP(id)
}

func (n Node) dial(ctx context.Context) (*wire, error) {
	server, e := n.Profile.TLS()
	if e != nil {
		return nil, e
	}
	_, pub, e := parseCert(n.Profile.Certificate)
	if e != nil {
		return nil, e
	}
	target := "wss://" + n.Profile.Endpoint + "/v1"
	if n.Profile.Gateway {
		ip, _, _ := n.Profile.Address()
		server = &tls.Config{MinVersion: tls.VersionTLS12}
		target = "wss://" + ip + "/moonlink/v1"
	}
	// Ignore environment web proxies. This socket carries authenticated signaling
	// and, only if ICE fails or the user requests it, encrypted QUIC packets.
	tr := &http.Transport{TLSClientConfig: server, TLSHandshakeTimeout: 7 * time.Second, DisableKeepAlives: true}
	client := &http.Client{Transport: tr, CheckRedirect: func(_ *http.Request, _ []*http.Request) error { return http.ErrUseLastResponse }}
	hand, finish := context.WithTimeout(ctx, 10*time.Second)
	defer finish()
	challenge := randomID() + randomID()
	headers := http.Header{}
	headers.Set("X-MoonLink-Challenge", challenge)
	c, _, e := websocket.Dial(hand, target, &websocket.DialOptions{HTTPClient: client, HTTPHeader: headers})
	if e != nil {
		return nil, e
	}
	w := newWire(ctx, c)
	var first Message
	if e = w.readFirst(&first); e != nil || first.Kind != "challenge" || !idPattern.MatchString(first.Nonce) || !ed25519.Verify(pub, []byte("MoonLink server v1:"+challenge+":"+first.Nonce), first.Signature) {
		c.CloseNow()
		return nil, errors.New("could not authenticate server")
	}
	if e = w.send(Message{Kind: "login", Signature: ed25519.Sign(n.Identity.Private, proof(first.Nonce)), Name: cleanName(n.Name), Certificate: n.Identity.Cert.Certificate[0]}); e != nil {
		c.CloseNow()
		return nil, e
	}
	return w, nil
}
func (n Node) Run(ctx context.Context, commands <-chan Command, emit func(Event)) {
	delay := time.Second
	for ctx.Err() == nil {
		start := time.Now()
		n.runOnce(ctx, commands, emit)
		if ctx.Err() != nil {
			return
		}
		emit(Event{Kind: "offline", ID: n.Identity.ID})
		if time.Since(start) > 20*time.Second {
			delay = time.Second
		}
		select {
		case <-ctx.Done():
			return
		case <-time.After(delay):
		}
		delay = min(delay*2, 12*time.Second)
	}
}
func (n Node) runOnce(parent context.Context, commands <-chan Command, emit func(Event)) {
	ctx, cancel := context.WithCancel(parent)
	defer cancel()
	w, e := n.dial(ctx)
	if e != nil {
		return
	}
	defer w.c.CloseNow()
	go w.keepalive()
	inbox := make(chan Message, 40)
	var slot packetSlot
	go func() {
		defer cancel()
		for {
			t, b, err := w.c.Read(ctx)
			if err != nil {
				return
			}
			if t == websocket.MessageBinary {
				slot.feed(b)
				continue
			}
			var msg Message
			if json.Unmarshal(b, &msg) != nil {
				return
			}
			select {
			case inbox <- msg:
			case <-ctx.Done():
				return
			}
		}
	}()
	peers := make(map[string]Peer)
	var session *session
	joined, hosting := false, false
	events := make(chan Event, 32)
	cleanup := func(reason string, notify bool) {
		if session == nil {
			return
		}
		old := session
		session = nil
		slot.clear()
		old.cancel()
		if notify {
			w.send(Message{Kind: "stop", SID: old.sid})
		}
		emit(Event{Kind: reason, SID: old.sid, Peer: old.other.ID, Host: old.host})
	}
	defer cleanup("closed", false)
	tick := time.NewTicker(time.Second)
	defer tick.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-tick.C:
			if session != nil && !session.up && time.Since(session.born) > 90*time.Second {
				cleanup("timeout", true)
			}
		case ev := <-events:
			if session == nil || ev.SID != session.sid {
				continue
			}
			switch ev.Kind {
			case "failed", "closed":
				cleanup(ev.Kind, true)
			case "up":
				session.up = true
				emit(ev)
			default:
				emit(ev)
			}
		case cmd, ok := <-commands:
			if !ok {
				return
			}
			switch cmd.Kind {
			case "requestJoin":
				if !joined {
					w.send(Message{Kind: cmd.Kind})
				}
			case "memberAdd", "memberReject", "memberRemove":
				if joined && idPattern.MatchString(cmd.Peer) {
					w.send(Message{Kind: cmd.Kind, Peer: cmd.Peer})
				}
			case "ready":
				hosting = cmd.Ready
				if joined {
					w.send(Message{Kind: "ready", Ready: hosting})
				}
				if !hosting && session != nil && session.host {
					cleanup("closed", true)
				}
			case "connect":
				peer, exists := peers[cmd.Peer]
				if !joined || !exists || !peer.Online || !peer.Ready {
					emit(Event{Kind: "notReady", Peer: cmd.Peer})
					continue
				}
				if session != nil {
					emit(Event{Kind: "busy", Peer: cmd.Peer})
					continue
				}
				policy := validPolicy(cmd.Policy)
				session = newSession(ctx, n, peer, randomID(), false, policy, w, events)
				w.send(Message{Kind: "connect", SID: session.sid, Peer: peer.ID, Known: cmd.Known, Policy: policy})
				emit(Event{Kind: "asking", SID: session.sid, Peer: peer.ID, Name: peer.Name})
			case "accept", "deny":
				if session != nil && session.host && !session.started && session.sid == cmd.SID && session.other.ID == cmd.Peer && hosting {
					session.allowed = cmd.Kind == "accept"
					session.known = cmd.Known
					w.send(Message{Kind: cmd.Kind, SID: cmd.SID, Known: cmd.Known})
				}
			case "stop":
				if session != nil && (cmd.SID == "" || session.sid == cmd.SID) {
					cleanup("closed", true)
				}
			case "pair":
				if session != nil && session.up && !session.host && session.sid == cmd.SID && goodPin(cmd.Pin) {
					select {
					case session.pin <- cmd.Pin:
					default:
					}
				}
			}
		case msg := <-inbox:
			switch msg.Kind {
			case "duplicate", "saveFailed", "memberLimit":
				emit(Event{Kind: msg.Kind, ID: n.Identity.ID})
			case "rejected", "unregistered", "pending":
				joined = false
				hosting = false
				clear(peers)
				cleanup("closed", false)
				emit(Event{Kind: msg.Kind, ID: n.Identity.ID})
			case "roster":
				old := joined
				joined = true
				clear(peers)
				data := Event{Kind: "roster", ID: n.Identity.ID, Owner: msg.Owner, Peers: []Device{}, Waiting: []Device{}}
				for _, p := range msg.Members {
					if p.ID == n.Identity.ID || !idPattern.MatchString(p.ID) {
						continue
					}
					if p.Online {
						_, key, err := parseCert(p.Cert)
						if err != nil || idFor(key) != p.ID {
							continue
						}
					}
					p.Name = cleanName(p.Name)
					peers[p.ID] = p
					data.Peers = append(data.Peers, Device{p.ID, p.Name, n.address(p.ID), p.Online, p.Ready})
				}
				slices.SortFunc(data.Peers, func(a, b Device) int { return bytes.Compare([]byte(a.ID), []byte(b.ID)) })
				for _, p := range msg.Waiting {
					if !idPattern.MatchString(p.ID) {
						continue
					}
					_, key, err := parseCert(p.Cert)
					if err == nil && idFor(key) == p.ID {
						data.Waiting = append(data.Waiting, Device{p.ID, cleanName(p.Name), "", true, false})
					}
				}
				if session != nil && !peers[session.other.ID].Online {
					cleanup("closed", true)
				}
				emit(data)
				if !old && hosting {
					w.send(Message{Kind: "ready", Ready: true})
				}
			case "request":
				p, ok := peers[msg.Peer]
				if !hosting || !joined || session != nil || !ok || !p.Online || !tagPattern.MatchString(msg.SID) {
					w.send(Message{Kind: "deny", SID: msg.SID})
					continue
				}
				session = newSession(ctx, n, p, msg.SID, true, validPolicy(msg.Policy), w, events)
				emit(Event{Kind: "request", Host: true, Name: p.Name, SID: msg.SID, Peer: p.ID, Known: msg.Known})
			case "notReady", "busy", "denied", "closed":
				if session != nil && session.sid == msg.SID {
					cleanup(msg.Kind, false)
				}
			case "accepted":
				if session == nil || session.started || session.sid != msg.SID || session.other.ID != msg.Peer || msg.Turn == nil {
					continue
				}
				if session.host && (!session.allowed || !hosting || session.known != msg.Known) {
					cleanup("closed", true)
					continue
				}
				session.started = true
				session.known = msg.Known
				slot.set(session.pc)
				emit(Event{Kind: "checking", Peer: msg.Peer, SID: msg.SID, Host: session.host})
				go session.run(*msg.Turn)
			case "ice", "fallback":
				if session == nil || !session.started || session.sid != msg.SID || session.other.ID != msg.Peer {
					continue
				}
				if msg.Kind == "fallback" {
					session.pc.relay(false)
				} else if msg.Desc != nil {
					select {
					case session.remote <- *msg.Desc:
					default:
					}
				}
			}
		}
	}
}
func goodPin(s string) bool {
	if len(s) != 4 {
		return false
	}
	for _, c := range s {
		if c < '0' || c > '9' {
			return false
		}
	}
	return true
}
func validPolicy(p string) string {
	if p == "relay" || p == "https" {
		return p
	}
	return "auto"
}
func decodeTag(s string) []byte { b, _ := hex.DecodeString(s); return b }
