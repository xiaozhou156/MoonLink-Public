// SPDX-License-Identifier: MIT
package link

import (
	"context"
	"encoding/json"
	"errors"
	"github.com/coder/websocket"
	"sync"
	"time"
)

type Peer struct {
	ID     string `json:"id"`
	Name   string `json:"name"`
	Cert   []byte `json:"cert,omitempty"`
	Ready  bool   `json:"ready,omitempty"`
	Online bool   `json:"online,omitempty"`
}
type Ticket struct {
	User     string `json:"user"`
	Password string `json:"password"`
}
type Desc struct {
	Frag       string   `json:"frag"`
	Pwd        string   `json:"pwd"`
	Candidates []string `json:"candidates"`
}
type Message struct {
	Kind        string  `json:"kind"`
	ID          string  `json:"id,omitempty"`
	Peer        string  `json:"peer,omitempty"`
	SID         string  `json:"sid,omitempty"`
	Name        string  `json:"name,omitempty"`
	Nonce       string  `json:"nonce,omitempty"`
	Signature   []byte  `json:"signature,omitempty"`
	Certificate []byte  `json:"certificate,omitempty"`
	Ready       bool    `json:"ready,omitempty"`
	Owner       bool    `json:"owner,omitempty"`
	Members     []Peer  `json:"members,omitempty"`
	Waiting     []Peer  `json:"waiting,omitempty"`
	Desc        *Desc   `json:"ice,omitempty"`
	Turn        *Ticket `json:"turn,omitempty"`
	Policy      string  `json:"policy,omitempty"`
	Known       bool    `json:"known,omitempty"`
}

func proof(nonce string) []byte { return []byte("MoonLink network membership v1:" + nonce) }

type wire struct {
	c   *websocket.Conn
	ctx context.Context
	mu  sync.Mutex
}

func newWire(ctx context.Context, c *websocket.Conn) *wire {
	c.SetReadLimit(64 * 1024)
	return &wire{ctx: ctx, c: c}
}
func (w *wire) write(t websocket.MessageType, b []byte) error {
	w.mu.Lock()
	defer w.mu.Unlock()
	ctx, done := context.WithTimeout(w.ctx, 6*time.Second)
	defer done()
	return w.c.Write(ctx, t, b)
}
func (w *wire) send(m Message) error {
	b, e := json.Marshal(m)
	if e != nil {
		return e
	}
	return w.write(websocket.MessageText, b)
}
func (w *wire) readFirst(m *Message) error {
	ctx, cancel := context.WithTimeout(w.ctx, 8*time.Second)
	defer cancel()
	t, b, e := w.c.Read(ctx)
	if e != nil {
		return e
	}
	if t != websocket.MessageText || len(b) > 4096 {
		return errors.New("invalid hello")
	}
	return json.Unmarshal(b, m)
}
func (w *wire) keepalive() {
	t := time.NewTicker(20 * time.Second)
	defer t.Stop()
	for {
		select {
		case <-w.ctx.Done():
			return
		case <-t.C:
			c, stop := context.WithTimeout(w.ctx, 9*time.Second)
			err := w.c.Ping(c)
			stop()
			if err != nil {
				w.c.CloseNow()
				return
			}
		}
	}
}
