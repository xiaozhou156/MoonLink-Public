// SPDX-License-Identifier: MIT
package link

import (
	"bytes"
	"context"
	"crypto/rand"
	"encoding/base64"
	"fmt"
	"io"
	"net"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"
)

const testBase = 55689

type peerTest struct {
	id     string
	input  chan Command
	events chan Event
}

func startTest(t *testing.T, n Node) *peerTest {
	ctx, cancel := context.WithCancel(context.Background())
	p := &peerTest{n.Identity.ID, make(chan Command, 12), make(chan Event, 100)}
	done := make(chan struct{})
	go func() {
		defer close(done)
		n.Run(ctx, p.input, func(e Event) {
			select {
			case p.events <- e:
			case <-ctx.Done():
			}
		})
	}()
	t.Cleanup(func() {
		cancel()
		select {
		case <-done:
		case <-time.After(6 * time.Second):
			t.Error("node did not exit")
		}
	})
	return p
}
func (p *peerTest) until(t *testing.T, kind string, cond func(Event) bool) Event {
	t.Helper()
	timeout := time.NewTimer(18 * time.Second)
	defer timeout.Stop()
	log := ""
	for {
		select {
		case <-timeout.C:
			t.Fatalf("waiting for %s after %s", kind, log)
		case e := <-p.events:
			if e.Kind == kind && (cond == nil || cond(e)) {
				return e
			}
			if e.Kind == "failed" || e.Kind == "offline" || e.Kind == "duplicate" {
				t.Fatalf("%s waiting for %s after %s", e.Kind, kind, log)
			}
			log += e.Kind + " "
		}
	}
}
func (p *peerTest) wait(t *testing.T, kind string) Event { t.Helper(); return p.until(t, kind, nil) }
func hostServices(t *testing.T) {
	for _, off := range tcpOffset {
		l, e := net.Listen("tcp4", "127.0.0.1:"+portText(testBase+off))
		if e != nil {
			t.Fatal(e)
		}
		t.Cleanup(func() { l.Close() })
		go func() {
			for {
				c, e := l.Accept()
				if e != nil {
					return
				}
				go func() { defer c.Close(); io.Copy(c, c) }()
			}
		}()
	}
	for _, off := range udpOffset {
		u, e := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: testBase + off})
		if e != nil {
			t.Fatal(e)
		}
		t.Cleanup(func() { u.Close() })
		go func() {
			packet := make([]byte, 65536)
			for {
				n, a, e := u.ReadFromUDP(packet)
				if e != nil {
					return
				}
				u.WriteToUDP(packet[:n], a)
			}
		}()
	}
}
func checkServices(t *testing.T, id string) {
	t.Helper()
	for _, off := range tcpOffset {
		c, e := net.DialTimeout("tcp4", Alias(id)+":"+portText(testBase+off), time.Second)
		if e != nil {
			t.Fatal(e)
		}
		c.SetDeadline(time.Now().Add(5 * time.Second))
		in := make([]byte, 30000)
		rand.Read(in)
		_, e = c.Write(in)
		if e != nil {
			t.Fatal(e)
		}
		out := make([]byte, len(in))
		_, e = io.ReadFull(c, out)
		if e != nil || !bytes.Equal(in, out) {
			t.Fatalf("stream %d failed: %v", off, e)
		}
		c.Close()
	}
	for i, off := range udpOffset {
		c, e := net.Dial("udp4", Alias(id)+":"+portText(testBase+off))
		if e != nil {
			t.Fatal(e)
		}
		c.SetDeadline(time.Now().Add(4 * time.Second))
		in := make([]byte, []int{1024, 1420, 2200, 33, 6000}[i])
		rand.Read(in)
		_, e = c.Write(in)
		if e != nil {
			t.Fatal(e)
		}
		out := make([]byte, 65536)
		n, e := c.Read(out)
		if e != nil || !bytes.Equal(in, out[:n]) {
			t.Fatalf("datagram %d failed: %v", off, e)
		}
		c.Close()
	}
}
func mustID(t *testing.T) ID {
	t.Helper()
	id, e := NewID(NewSeed())
	if e != nil {
		t.Fatal(e)
	}
	return id
}
func TestIdentity(t *testing.T) {
	a, b := mustID(t), mustID(t)
	if _, e := a.TLS(b.Cert.Certificate[0], a.ID, randomID(), true); e == nil {
		t.Fatal("accepted a different key")
	}
	if _, e := a.TLS(b.Cert.Certificate[0], b.ID, randomID(), true); e != nil {
		t.Fatal(e)
	}
	if viable(net.ParseIP("100.100.1.10"), false) || viable(net.ParseIP("127.0.0.1"), false) || viable(net.ParseIP("169.254.1.1"), false) {
		t.Fatal("unexpected overlay/loopback candidate")
	}
	for _, x := range []string{"", "hello", "12345", "锛戯紥锛擄紨", "123\n"} {
		if goodPin(x) {
			t.Fatal("invalid PIN accepted")
		}
	}
}
func TestPairAndRoute(t *testing.T) {
	hostServices(t)
	a, b := mustID(t), mustID(t)
	cfg, e := NewConfig("127.0.0.1:50443", a.ID)
	if e != nil {
		t.Fatal(e)
	}
	path := filepath.Join(t.TempDir(), "hub.json")
	if e = cfg.Save(path); e != nil {
		t.Fatal(e)
	}
	h, e := RunHub(cfg, path, "127.0.0.1")
	if e != nil {
		t.Fatal(e)
	}
	defer h.Close()
	profile, _ := cfg.Profile()
	host := startTest(t, Node{Identity: a, Name: "host", Profile: profile, LoopbackTest: true, TestPort: testBase})
	client := startTest(t, Node{Identity: b, Name: "client", Profile: profile, LoopbackTest: true, TestPort: testBase})
	if !host.wait(t, "roster").Owner {
		t.Fatal("owner")
	}
	client.wait(t, "unregistered")
	client.input <- Command{Kind: "requestJoin"}
	host.until(t, "roster", func(v Event) bool { return len(v.Waiting) == 1 && v.Waiting[0].ID == b.ID })
	host.input <- Command{Kind: "memberReject", Peer: b.ID}
	client.wait(t, "rejected")
	client.input <- Command{Kind: "requestJoin"}
	host.until(t, "roster", func(v Event) bool { return len(v.Waiting) == 1 && v.Waiting[0].ID == b.ID })
	host.input <- Command{Kind: "memberAdd", Peer: b.ID}
	client.wait(t, "roster")
	host.input <- Command{Kind: "ready", Ready: true}
	client.until(t, "roster", func(v Event) bool { return len(v.Peers) == 1 && v.Peers[0].Ready })
	client.input <- Command{Kind: "connect", Peer: a.ID}
	req := host.wait(t, "request")
	host.input <- Command{Kind: "deny", Peer: b.ID, SID: req.SID}
	client.wait(t, "denied")
	host.wait(t, "denied")
	for _, policy := range []string{"auto", "relay", "https"} {
		t.Log("starting", policy)
		count := h.RelayBytes()
		client.input <- Command{Kind: "connect", Peer: a.ID, Policy: policy}
		req := host.wait(t, "request")
		host.input <- Command{Kind: "accept", Peer: b.ID, SID: req.SID}
		client.wait(t, "checking")
		active := client.wait(t, "up")
		host.wait(t, "up")
		t.Log(policy, active.Route)
		if policy == "auto" && active.Route != "direct" && active.Route != "p2p" {
			t.Fatal("missed direct route")
		}
		if policy == "relay" && active.Route != "turn" {
			t.Fatal("missed UDP relay")
		}
		if policy == "https" && active.Route != "https" {
			t.Fatal("missed TLS relay")
		}
		client.input <- Command{Kind: "pair", SID: req.SID, Pin: "9087"}
		if host.wait(t, "pair").Pin != "9087" {
			t.Fatal("native approval exchange")
		}
		checkServices(t, a.ID)
		if (h.RelayBytes() > count) != (policy == "https") {
			t.Fatal("unexpected websocket relay")
		}
		client.input <- Command{Kind: "stop", SID: active.SID}
		host.wait(t, "closed")
		client.wait(t, "closed")
	}
	host.input <- Command{Kind: "memberRemove", Peer: b.ID}
	client.wait(t, "rejected")
	saved, e := ReadConfig(path)
	if e != nil || len(saved.Members) != 1 {
		t.Fatal("revocation failed", e)
	}
}
func TestApprovedGateway(t *testing.T) {
	profile := os.Getenv("MOONLINK_APPROVED_TEST_PROFILE")
	if profile == "" {
		t.Skip("private deployment profile not set")
	}
	p, e := ParseProfile(profile)
	if e != nil {
		t.Fatal(e)
	}
	c := startTest(t, Node{Identity: mustID(t), Profile: p, Name: "MoonLink isolated health check"})
	c.wait(t, "unregistered")
	fmt.Println("PASS signed public gateway, unregistered node denied peers")
}

// Opt-in verification for a private deployment. Both endpoints are test peers
// under our control. This test never forwards a real desktop or a user's inputs.
func TestPrivateRelay(t *testing.T) {
	if os.Getenv("MOONLINK_TEST_OWNER_PIPE") != "yes" {
		t.Skip("owner opt-in is required")
	}
	seed, e := io.ReadAll(io.LimitReader(os.Stdin, 128))
	if e != nil {
		t.Fatal("missing owner")
	}
	raw, e := base64.StdEncoding.DecodeString(strings.TrimSpace(string(seed)))
	clear(seed)
	if e != nil {
		t.Fatal("invalid owner")
	}
	a, e := NewID(raw)
	clear(raw)
	if e != nil {
		t.Fatal(e)
	}
	prof, e := ParseProfile(os.Getenv("MOONLINK_APPROVED_TEST_PROFILE"))
	if e != nil {
		t.Fatal(e)
	}
	b := mustID(t)
	hostServices(t)
	host := startTest(t, Node{Identity: a, Name: "MoonLink local self-test", Profile: prof, LoopbackTest: true, TestPort: testBase})
	client := startTest(t, Node{Identity: b, Name: "MoonLink test peer", Profile: prof, LoopbackTest: true, TestPort: testBase})
	if !host.wait(t, "roster").Owner {
		t.Fatal("wrong owner")
	}
	client.wait(t, "unregistered")
	client.input <- Command{Kind: "requestJoin"}
	host.until(t, "roster", func(v Event) bool {
		for _, p := range v.Waiting {
			if p.ID == b.ID {
				return true
			}
		}
		return false
	})
	host.input <- Command{Kind: "memberAdd", Peer: b.ID}
	defer func() {
		host.input <- Command{Kind: "memberRemove", Peer: b.ID}
		client.wait(t, "rejected")
		t.Log("test peer removed")
	}()
	client.wait(t, "roster")
	host.input <- Command{Kind: "ready", Ready: true}
	client.until(t, "roster", func(v Event) bool {
		for _, p := range v.Peers {
			if p.ID == a.ID && p.Ready {
				return true
			}
		}
		return false
	})
	for _, policy := range []string{"auto", "relay", "https"} {
		client.input <- Command{Kind: "connect", Peer: a.ID, Policy: policy}
		r := host.wait(t, "request")
		if r.Peer != b.ID {
			t.Fatal("unrelated request")
		}
		host.input <- Command{Kind: "accept", Peer: b.ID, SID: r.SID}
		active := client.wait(t, "up")
		host.wait(t, "up")
		t.Log("deployed gateway policy", policy, "selected", active.Route)
		if policy == "auto" && active.Route != "direct" && active.Route != "p2p" {
			t.Error("no direct loopback")
		}
		if policy != "auto" && active.Route != "https" && active.Route != "turn" {
			t.Error("relay failed")
		}
		checkServices(t, a.ID)
		if policy == "https" {
			// Never send user media to the test service. An echo of random
			// bytes exercises the live reverse proxy and both directions.
			c, err := net.DialTimeout("tcp4", Alias(a.ID)+":"+portText(testBase), time.Second)
			if err != nil {
				t.Fatal(err)
			}
			defer c.Close()
			c.SetDeadline(time.Now().Add(25 * time.Second))
			raw := make([]byte, 1024*1024)
			rand.Read(raw)
			start := time.Now()
			buf := make([]byte, len(raw))
			done := make(chan error, 1)
			go func() { _, e := c.Write(raw); done <- e }()
			_, err = io.ReadFull(c, buf)
			if <-done != nil || err != nil || !bytes.Equal(buf, raw) {
				t.Fatal("live payload integrity check failed")
			}
			t.Log("live 1 MiB synthetic echo succeeded in", time.Since(start).Round(time.Millisecond))
			c.Close()
		}
		client.input <- Command{Kind: "stop", SID: active.SID}
		client.wait(t, "closed")
		host.wait(t, "closed")
	}
}

// A deployment with closed server UDP ports still supports peer UDP. Both
// sessions below use synthetic bytes and test-only loopback endpoints.
func TestGatewayFallbackAndRevocation(t *testing.T) {
	hostServices(t)
	a, b := mustID(t), mustID(t)
	cfg, e := NewConfig("127.0.0.1:50444", a.ID)
	if e != nil {
		t.Fatal(e)
	}
	cfg.Members[b.ID] = "peer"
	h, e := RunGateway(cfg, "")
	if e != nil {
		t.Fatal(e)
	}
	defer h.Close()
	if h.turn != nil {
		t.Fatal("unexpected TURN in proxy-only mode")
	}
	udp, e := net.ListenPacket("udp4", cfg.Endpoint)
	if e != nil {
		t.Fatal("proxy-only mode must not occupy a UDP socket", e)
	}
	udp.Close()
	profile, _ := cfg.Profile()
	host := startTest(t, Node{Identity: a, Name: "first", Profile: profile, LoopbackTest: true, TestPort: testBase})
	client := startTest(t, Node{Identity: b, Name: "second", Profile: profile, LoopbackTest: true, TestPort: testBase})
	host.wait(t, "roster")
	client.wait(t, "roster")
	host.input <- Command{Kind: "ready", Ready: true}
	client.until(t, "roster", func(v Event) bool { return len(v.Peers) == 1 && v.Peers[0].Ready })
	// Non-owner attempts to remove the owner must not be applied.
	client.input <- Command{Kind: "memberRemove", Peer: a.ID}
	for _, policy := range []string{"auto", "relay"} {
		client.input <- Command{Kind: "connect", Peer: a.ID, Policy: policy}
		req := host.wait(t, "request")
		host.input <- Command{Kind: "accept", Peer: b.ID, SID: req.SID}
		active := client.wait(t, "up")
		host.wait(t, "up")
		switch policy {
		case "auto":
			if active.Route != "direct" {
				t.Fatal(active.Route)
			}
			checkServices(t, a.ID)
			if h.RelayBytes() != 0 {
				t.Fatal("unexpected traffic over gateway")
			}
			// Same signal either peer sends on ICE loss. The original QUIC
			// connection and all protocol forwarding sockets must survive it.
			h.mu.Lock()
			for _, p := range h.all {
				p.publish(Message{Kind: "fallback", Peer: p.target.peer.ID, SID: p.sid})
			}
			h.mu.Unlock()
			client.until(t, "path", func(ev Event) bool { return ev.Route == "https" && ev.SID == req.SID })
			checkServices(t, a.ID)
			if h.RelayBytes() == 0 {
				t.Fatal("failed to switch to private relay")
			}
			client.input <- Command{Kind: "stop", SID: req.SID}
			host.wait(t, "closed")
			client.wait(t, "closed")
		case "relay":
			if active.Route != "https" {
				t.Fatal("UDP unavailable, expected HTTPS")
			}
			checkServices(t, a.ID)
			host.input <- Command{Kind: "memberRemove", Peer: b.ID}
			host.wait(t, "closed")
			client.wait(t, "rejected")
			host.until(t, "roster", func(v Event) bool { return v.Owner && len(v.Peers) == 0 })
		}
	}
}

func TestPhoneAddress(t *testing.T) {
	id := mustID(t).ID
	if (Node{SingleLoopback: true}).address(id) != "127.0.0.1" {
		t.Fatal("mobile loopback")
	}
	if (Node{}).address(id) != Alias(id) {
		t.Fatal("desktop alias")
	}
}
