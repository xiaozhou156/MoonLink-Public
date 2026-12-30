// SPDX-License-Identifier: MIT
// Package mobile exposes a controller-only view of the desktop network.
// The native app, not the WebView, holds identity, certificates and pairing codes.
package mobile

import (
	"context"
	"encoding/json"
	"errors"
	"regexp"
	"strings"
	"sync"
	"time"

	link "moonlink.local/link"
)

type Controller struct {
	ctx       context.Context
	cancel    context.CancelFunc
	commands  chan link.Command
	events    chan []byte
	done      chan struct{}
	closeOnce sync.Once
}

func Start(seed []byte, profile, name string) (*Controller, error) {
	id, err := link.NewID(seed)
	if err != nil {
		return nil, err
	}
	p, err := link.ParseProfile(profile)
	if err != nil {
		return nil, err
	}
	name = strings.TrimSpace(name)
	if name == "" || len([]rune(name)) > 48 {
		return nil, errors.New("invalid device name")
	}
	n := link.Node{Identity: id, Name: name, Profile: p, SingleLoopback: true}
	ctx, cancel := context.WithCancel(context.Background())
	c := &Controller{ctx: ctx, cancel: cancel, commands: make(chan link.Command, 16), events: make(chan []byte, 64), done: make(chan struct{})}
	c.emit(link.Event{Kind: "identity", ID: id.ID, Name: name})
	go func() {
		defer close(c.done)
		defer cancel()
		n.Run(ctx, c.commands, c.emit)
	}()
	return c, nil
}

func (c *Controller) Close() {
	c.closeOnce.Do(c.cancel)
	select {
	case <-c.done:
	case <-time.After(2 * time.Second):
	}
}

func (c *Controller) emit(e link.Event) {
	// Never expose inbound host requests, other devices' enrollment requests,
	// unused addresses or PINs on the display channel.
	if e.Host || e.Kind == "request" || e.Kind == "pair" {
		return
	}
	e.Pin = ""
	e.Waiting = nil
	for i := range e.Peers {
		e.Peers[i].IP = ""
	}
	buf, err := json.Marshal(e)
	if err != nil {
		return
	}
	if e.Kind == "path" && len(c.events) > 8 {
		return
	}
	select {
	case <-c.ctx.Done():
	case c.events <- buf:
	}
}

var (
	device = regexp.MustCompile("^[a-f0-9]{64}$")
	tag    = regexp.MustCompile("^[a-f0-9]{32}$")
	code   = regexp.MustCompile("^[0-9]{4}$")
)

func decode(data []byte) (link.Command, bool) {
	var in link.Command
	if len(data) > 768 || json.Unmarshal(data, &in) != nil {
		return link.Command{}, false
	}
	cmd := link.Command{Kind: in.Kind}
	switch in.Kind {
	case "requestJoin":
	case "connect":
		if !device.MatchString(in.Peer) {
			return cmd, false
		}
		cmd.Peer = in.Peer
		cmd.Known = in.Known
		cmd.Policy = "auto"
		if in.Policy == "relay" || in.Policy == "https" {
			cmd.Policy = in.Policy
		}
	case "stop":
		if in.SID != "" && !tag.MatchString(in.SID) {
			return cmd, false
		}
		cmd.SID = in.SID
	case "pair":
		if !tag.MatchString(in.SID) || !code.MatchString(in.Pin) {
			return cmd, false
		}
		cmd.SID = in.SID
		cmd.Pin = in.Pin
	default:
		return cmd, false
	}
	return cmd, true
}

func (c *Controller) Send(data []byte) bool {
	cmd, ok := decode(data)
	if !ok || c.ctx.Err() != nil {
		return false
	}
	select {
	case c.commands <- cmd:
		return true
	default:
		return false
	}
}

func (c *Controller) Next() []byte {
	timer := time.NewTimer(650 * time.Millisecond)
	defer timer.Stop()
	select {
	case <-c.ctx.Done():
		return nil
	case <-timer.C:
		return nil
	case buf := <-c.events:
		return buf
	}
}
