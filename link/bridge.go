// SPDX-License-Identifier: MIT
package link

import (
	"context"
	"encoding/binary"
	"errors"
	"github.com/quic-go/quic-go"
	"io"
	"net"
	"strconv"
	"sync"
	"sync/atomic"
	"time"
)

// Only the bundled streaming protocol is reachable. No management HTTP,
// arbitrary destination, shell, filesystem or general-purpose forwarding.
var tcpOffset = [...]int{0, -5, 21}
var udpOffset = [...]int{9, 10, 11, 13, 21}

const maxPiece = 1110
const header = 7

type bridge struct {
	s          *session
	ctx        context.Context
	cancel     context.CancelFunc
	conn       *quic.Conn
	listeners  []net.Listener
	ports      [len(udpOffset)]*flow
	base       int
	seq        atomic.Uint32
	videoBytes atomic.Uint64
}
type flow struct {
	sock     *net.UDPConn
	mu       sync.RWMutex
	receiver *net.UDPAddr
}

func portText(port int) string { return strconv.Itoa(port) }
func openBridge(s *session, c *quic.Conn) (*bridge, error) {
	ctx, stop := context.WithCancel(s.ctx)
	b := &bridge{s: s, conn: c, ctx: ctx, cancel: stop, base: 47989}
	if s.node.LoopbackTest && s.node.TestPort > 1024 && s.node.TestPort < 65000 {
		b.base = s.node.TestPort
	}
	addr := s.node.clientIP(s.other.ID)
	if !s.host {
		for _, off := range tcpOffset {
			ln, e := net.Listen("tcp4", net.JoinHostPort(addr, portText(b.base+off)))
			if e != nil {
				b.close()
				return nil, e
			}
			b.listeners = append(b.listeners, ln)
		}
	}
	for i, off := range udpOffset {
		var u *net.UDPConn
		var e error
		if s.host {
			// Sunshine opens its UDP ports only after the stream is launched.
			u, e = net.DialUDP("udp4", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1)}, &net.UDPAddr{IP: net.IPv4(127, 0, 0, 1), Port: b.base + off})
		} else {
			u, e = net.ListenUDP("udp4", &net.UDPAddr{IP: net.ParseIP(addr), Port: b.base + off})
		}
		if e != nil {
			b.close()
			return nil, e
		}
		u.SetReadBuffer(4 << 20)
		u.SetWriteBuffer(1 << 20)
		b.ports[i] = &flow{sock: u}
	}
	if s.host {
		go b.hostStreams()
	} else {
		for i, ln := range b.listeners {
			go b.clientStreams(i, ln)
		}
	}
	for i, f := range b.ports {
		go b.readUDP(i, f)
	}
	go b.datagrams()
	return b, nil
}
func (b *bridge) close() {
	b.cancel()
	for _, ln := range b.listeners {
		ln.Close()
	}
	for _, f := range b.ports {
		if f != nil {
			f.sock.Close()
		}
	}
}
func (b *bridge) pair() {
	ctx, stop := context.WithTimeout(b.ctx, 50*time.Second)
	defer stop()
	stream, e := b.conn.AcceptUniStream(ctx)
	if e != nil {
		return
	}
	stream.SetReadDeadline(time.Now().Add(4 * time.Second))
	body, e := io.ReadAll(io.LimitReader(stream, 5))
	if e == nil && goodPin(string(body)) {
		b.s.event(Event{Kind: "pair", Pin: string(body)})
	}
	clear(body)
}
func (b *bridge) clientStreams(i int, ln net.Listener) {
	slots := make(chan struct{}, 10)
	for {
		c, err := ln.Accept()
		if err != nil {
			return
		}
		if !c.RemoteAddr().(*net.TCPAddr).IP.IsLoopback() {
			c.Close()
			continue
		}
		select {
		case slots <- struct{}{}:
		default:
			c.Close()
			continue
		}
		go func() {
			defer func() { <-slots; c.Close() }()
			stream, e := b.conn.OpenStreamSync(b.ctx)
			if e != nil {
				return
			}
			if _, e = stream.Write([]byte{byte(i)}); e != nil {
				stream.CancelRead(1)
				stream.CancelWrite(1)
				return
			}
			b.forward(c, stream)
		}()
	}
}
func (b *bridge) hostStreams() {
	for {
		stream, e := b.conn.AcceptStream(b.ctx)
		if e != nil {
			return
		}
		go func() {
			var code [1]byte
			stream.SetReadDeadline(time.Now().Add(6 * time.Second))
			_, e := io.ReadFull(stream, code[:])
			if e != nil || int(code[0]) >= len(tcpOffset) {
				stream.CancelRead(1)
				stream.CancelWrite(1)
				return
			}
			stream.SetReadDeadline(time.Time{})
			d := net.Dialer{Timeout: 3 * time.Second, LocalAddr: &net.TCPAddr{IP: net.IPv4(127, 0, 0, 1)}}
			c, e := d.DialContext(b.ctx, "tcp4", "127.0.0.1:"+portText(b.base+tcpOffset[code[0]]))
			if e != nil {
				stream.CancelRead(1)
				stream.CancelWrite(1)
				return
			}
			defer c.Close()
			b.forward(c, stream)
		}()
	}
}
func (b *bridge) forward(c net.Conn, q *quic.Stream) {
	cancel := context.AfterFunc(b.ctx, func() { c.Close(); q.CancelRead(0); q.CancelWrite(0) })
	defer cancel()
	tcp := c.(*net.TCPConn)
	tcp.SetNoDelay(true)
	done := make(chan struct{})
	go func() {
		_, e := io.Copy(q, c)
		if e == nil {
			q.Close()
		} else {
			q.CancelWrite(1)
		}
		close(done)
	}()
	_, e := io.Copy(c, q)
	if e != nil {
		q.CancelRead(1)
	}
	tcp.CloseWrite()
	c.SetReadDeadline(time.Now().Add(4 * time.Second))
	<-done
}
func (b *bridge) readUDP(index int, f *flow) {
	data := make([]byte, 65536)
	packet := make([]byte, header+maxPiece)
	packet[0] = byte(index)
	for {
		n, a, e := f.sock.ReadFromUDP(data)
		if e != nil {
			if errors.Is(e, net.ErrClosed) || b.ctx.Err() != nil {
				return
			}
			time.Sleep(12 * time.Millisecond)
			continue
		}
		if a == nil || !a.IP.IsLoopback() || n == 0 {
			continue
		}
		if !b.s.host {
			f.mu.Lock()
			if f.receiver == nil || !a.IP.Equal(f.receiver.IP) || a.Port != f.receiver.Port {
				f.receiver = a
			}
			f.mu.Unlock()
		} else if index == 0 {
			b.videoBytes.Add(uint64(n))
		}
		binary.BigEndian.PutUint32(packet[1:5], b.seq.Add(1))
		packet[6] = byte((n + maxPiece - 1) / maxPiece)
		for k := 0; k < n; k += maxPiece {
			packet[5] = byte(k / maxPiece)
			size := copy(packet[header:], data[k:n])
			if b.conn.SendDatagram(packet[:header+size]) != nil {
				break
			}
		}
	}
}

type parts struct {
	start    time.Time
	port, of byte
	got      uint64
	data     []byte
	end      int
}

func (b *bridge) datagrams() {
	cache := map[uint32]*parts{}
	for {
		msg, e := b.conn.ReceiveDatagram(b.ctx)
		if e != nil {
			return
		}
		if len(msg) <= header || len(msg) > maxPiece+header || int(msg[0]) >= len(b.ports) {
			continue
		}
		index := msg[0]
		num, total := msg[5], msg[6]
		piece := msg[header:]
		if total == 0 || num >= total || total > 60 || num+1 < total && len(piece) != maxPiece {
			continue
		}
		payload := piece
		if total > 1 {
			seq := binary.BigEndian.Uint32(msg[1:5])
			p := cache[seq]
			if p == nil {
				if len(cache) >= 128 {
					now := time.Now()
					for key, old := range cache {
						if now.Sub(old.start) > 400*time.Millisecond {
							delete(cache, key)
						}
					}
					if len(cache) >= 128 {
						continue
					}
				}
				p = &parts{start: time.Now(), port: index, of: total, data: make([]byte, int(total)*maxPiece)}
				cache[seq] = p
			}
			if p.of != total || p.port != index || p.got&(uint64(1)<<num) != 0 {
				continue
			}
			p.got |= uint64(1) << num
			copy(p.data[int(num)*maxPiece:], piece)
			if num+1 == total {
				p.end = int(num)*maxPiece + len(piece)
			}
			if p.got != (uint64(1)<<total)-1 {
				continue
			}
			delete(cache, seq)
			if p.end > 65507 || time.Since(p.start) > 400*time.Millisecond {
				continue
			}
			payload = p.data[:p.end]
		}
		f := b.ports[index]
		if b.s.host {
			f.sock.Write(payload)
		} else {
			f.mu.RLock()
			dst := f.receiver
			f.mu.RUnlock()
			if dst != nil {
				n, e := f.sock.WriteToUDP(payload, dst)
				if e == nil && index == 0 {
					b.videoBytes.Add(uint64(n))
				}
			}
		}
	}
}
