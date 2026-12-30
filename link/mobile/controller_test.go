// SPDX-License-Identifier: MIT
package mobile

import (
	"context"
	"encoding/json"
	"strings"
	"testing"
	"time"

	link "moonlink.local/link"
)

func TestLimitedCommands(t *testing.T) {
	deviceID := strings.Repeat("a", 64)
	tagID := strings.Repeat("b", 32)
	for _, s := range []string{
		"ready", "memberAdd", "memberRemove", "deny", "accept", "request", "unknown", "memberReject",
	} {
		if _, ok := decode([]byte("{\"kind\":\"" + s + "\",\"ready\":true,\"peer\":\"" + deviceID + "\"}")); ok {
			t.Fatal(s)
		}
	}
	if cmd, ok := decode([]byte("{\"kind\":\"connect\",\"peer\":\"" + deviceID + "\",\"policy\":\"https\",\"known\":true,\"ready\":true}")); !ok || cmd.Ready || cmd.Policy != "https" || !cmd.Known {
		t.Fatal("connect")
	}
	for _, bad := range []string{
		"{}", "{\"kind\":\"connect\",\"peer\":\"127.0.0.1\"}", "{\"kind\":\"pair\",\"pin\":\"1234\"}",
		"{\"kind\":\"stop\",\"sid\":\"bad\"}", "{\"kind\":\"pair\",\"sid\":\"" + tagID + "\",\"pin\":\"12x4\"}",
		strings.Repeat("x", 1024),
	} {
		if _, ok := decode([]byte(bad)); ok {
			t.Fatal("invalid command")
		}
	}
	for _, good := range []string{"{\"kind\":\"requestJoin\"}", "{\"kind\":\"stop\"}", "{\"kind\":\"pair\",\"sid\":\"" + tagID + "\",\"pin\":\"0831\"}"} {
		if _, ok := decode([]byte(good)); !ok {
			t.Fatal("valid command")
		}
	}
}

func TestControllerIsolation(t *testing.T) {
	id, err := link.NewID(link.NewSeed())
	if err != nil {
		t.Fatal(err)
	}
	cfg, err := link.NewConfig("127.0.0.1:54327", id.ID)
	if err != nil {
		t.Fatal(err)
	}
	p, err := cfg.Profile()
	if err != nil {
		t.Fatal(err)
	}
	if _, err = Start(nil, p.Code(), "test"); err == nil {
		t.Fatal("missing key")
	}
	if _, err = Start(link.NewSeed(), "", "test"); err == nil {
		t.Fatal("missing profile")
	}
	c, err := Start(id.Private.Seed(), p.Code(), "测试 📱")
	if err != nil {
		t.Fatal(err)
	}
	var first link.Event
	if json.Unmarshal(c.Next(), &first) != nil || first.ID != id.ID || first.Name != "测试 📱" || first.Kind != "identity" {
		t.Fatal("identity")
	}
	c.Close()
	c.Close()
	if c.Send([]byte("{\"kind\":\"requestJoin\"}")) {
		t.Fatal("command accepted after close")
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	d := Controller{ctx: ctx, events: make(chan []byte, 8)}
	d.emit(link.Event{Kind: "pair", Pin: "1234"})
	d.emit(link.Event{Kind: "request", Host: true})
	d.emit(link.Event{Kind: "roster", Pin: "0123", Peers: []link.Device{{IP: "127.0.0.1"}}, Waiting: []link.Device{{Name: "not for display"}}})
	if len(d.events) != 1 {
		t.Fatal("inbound request exposed")
	}
	result := string(d.Next())
	for _, s := range []string{"0123", "1234", "127.0.0.1", "not for display"} {
		if strings.Contains(result, s) {
			t.Fatal("leaked private field")
		}
	}
	start := time.Now()
	cancel()
	if d.Next() != nil || time.Since(start) > time.Second {
		t.Fatal("cancel did not interrupt poll")
	}
}
