// SPDX-License-Identifier: MIT
// Package link connects a single MoonLink desktop session at a time.
package link

import (
	"bytes"
	"crypto/ed25519"
	"crypto/rand"
	"crypto/sha256"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"encoding/base64"
	"encoding/hex"
	"errors"
	"math/big"
	"net"
	"regexp"
	"strconv"
	"strings"
	"time"
)

const protocol = "moonlink/1"

var idPattern = regexp.MustCompile("^[0-9a-f]{64}$")
var tagPattern = regexp.MustCompile("^[0-9a-f]{32}$")

func randomID() string                 { b := make([]byte, 16); rand.Read(b); return hex.EncodeToString(b) }
func NewSeed() []byte                  { b := make([]byte, ed25519.SeedSize); rand.Read(b); return b }
func idFor(k ed25519.PublicKey) string { d := sha256.Sum256(k); return hex.EncodeToString(d[:]) }

type ID struct {
	Private ed25519.PrivateKey
	Cert    tls.Certificate
	ID      string
}

func NewID(seed []byte) (ID, error) {
	if len(seed) != ed25519.SeedSize {
		return ID{}, errors.New("missing device key")
	}
	k := ed25519.NewKeyFromSeed(seed)
	pub := k.Public().(ed25519.PublicKey)
	tmpl := &x509.Certificate{
		SerialNumber: new(big.Int).SetBytes(pub[:16]), Subject: pkix.Name{CommonName: "MoonLink device"},
		NotBefore: time.Date(2024, 1, 1, 0, 0, 0, 0, time.UTC), NotAfter: time.Date(2054, 1, 1, 0, 0, 0, 0, time.UTC),
		DNSNames: []string{"moonlink.invalid"}, KeyUsage: x509.KeyUsageDigitalSignature,
		ExtKeyUsage:           []x509.ExtKeyUsage{x509.ExtKeyUsageClientAuth, x509.ExtKeyUsageServerAuth},
		BasicConstraintsValid: true,
	}
	der, err := x509.CreateCertificate(rand.Reader, tmpl, tmpl, pub, k)
	if err != nil {
		return ID{}, err
	}
	cert := tls.Certificate{Certificate: [][]byte{der}, PrivateKey: k}
	return ID{k, cert, idFor(pub)}, nil
}

func parseCert(raw []byte) (*x509.Certificate, ed25519.PublicKey, error) {
	if len(raw) > 1024 {
		return nil, nil, errors.New("invalid identity")
	}
	x, e := x509.ParseCertificate(raw)
	if e != nil {
		return nil, nil, e
	}
	k, ok := x.PublicKey.(ed25519.PublicKey)
	if !ok || x.IsCA || len(k) != ed25519.PublicKeySize || x.CheckSignature(x.SignatureAlgorithm, x.RawTBSCertificate, x.Signature) != nil {
		return nil, nil, errors.New("invalid device certificate")
	}
	if e = x.VerifyHostname("moonlink.invalid"); e != nil {
		return nil, nil, e
	}
	return x, k, nil
}
func (d ID) TLS(raw []byte, expected, session string, server bool) (*tls.Config, error) {
	cert, k, e := parseCert(raw)
	if e != nil || idFor(k) != expected || expected == d.ID {
		return nil, errors.New("device identity mismatch")
	}
	roots := x509.NewCertPool()
	roots.AddCert(cert)
	cfg := &tls.Config{MinVersion: tls.VersionTLS13, NextProtos: []string{protocol + "/" + session},
		Certificates: []tls.Certificate{d.Cert}, SessionTicketsDisabled: true,
		VerifyConnection: func(cs tls.ConnectionState) error {
			if len(cs.PeerCertificates) != 1 || !bytes.Equal(raw, cs.PeerCertificates[0].Raw) {
				return errors.New("unapproved peer")
			}
			return nil
		}}
	if server {
		cfg.ClientAuth = tls.RequireAndVerifyClientCert
		cfg.ClientCAs = roots
	} else {
		cfg.ServerName = "moonlink.invalid"
		cfg.RootCAs = roots
	}
	return cfg, nil
}

// A deployment profile is public. It identifies a server, never grants membership.
type Profile struct {
	Endpoint    string `json:"endpoint"`
	Certificate []byte `json:"certificate"`
	Gateway     bool   `json:"gateway,omitempty"`
}

func (p Profile) Address() (string, int, error) {
	h, s, e := net.SplitHostPort(p.Endpoint)
	n, err := strconv.Atoi(s)
	ip := net.ParseIP(h)
	if err != nil || e != nil || n < 1 || n > 65535 || ip == nil || ip.To4() == nil || ip.String() != h || ip.IsUnspecified() || ip.IsMulticast() {
		return "", 0, errors.New("invalid server address")
	}
	return h, n, nil
}
func (p Profile) TLS() (*tls.Config, error) {
	if _, _, err := p.Address(); err != nil {
		return nil, err
	}
	cert, _, e := parseCert(p.Certificate)
	if e != nil {
		return nil, e
	}
	pool := x509.NewCertPool()
	pool.AddCert(cert)
	return &tls.Config{RootCAs: pool, ServerName: "moonlink.invalid", MinVersion: tls.VersionTLS13, VerifyConnection: func(s tls.ConnectionState) error {
		if len(s.PeerCertificates) != 1 || !bytes.Equal(p.Certificate, s.PeerCertificates[0].Raw) {
			return errors.New("unexpected server identity")
		}
		return nil
	}}, nil
}
func (p Profile) Code() string {
	prefix := "moonlink://"
	if p.Gateway {
		prefix = "moonlink+https://"
	}
	return prefix + p.Endpoint + "#" + base64.RawURLEncoding.EncodeToString(p.Certificate)
}
func ParseProfile(raw string) (Profile, error) {
	a, b, ok := strings.Cut(strings.TrimSpace(raw), "#")
	gateway := strings.HasPrefix(a, "moonlink+https://")
	if gateway {
		a = "moonlink://" + strings.TrimPrefix(a, "moonlink+https://")
	}
	if !ok || !strings.HasPrefix(a, "moonlink://") || len(raw) > 1600 {
		return Profile{}, errors.New("invalid profile")
	}
	cert, e := base64.RawURLEncoding.DecodeString(b)
	if e != nil {
		return Profile{}, e
	}
	p := Profile{strings.TrimPrefix(a, "moonlink://"), cert, gateway}
	_, e = p.TLS()
	return p, e
}
func Alias(id string) string {
	b, e := hex.DecodeString(id)
	if e != nil || len(b) != 32 {
		return ""
	}
	return net.IPv4(127, byte(32+int(b[0])%192), b[1], byte(1+int(b[2])%254)).String()
}
func cleanName(s string) string {
	s = strings.Map(func(r rune) rune {
		if r < ' ' || r == 127 || r >= 0x202a && r <= 0x202e || r >= 0x2066 && r <= 0x2069 {
			return -1
		}
		return r
	}, strings.TrimSpace(s))
	if len([]rune(s)) > 48 {
		s = string([]rune(s)[:48])
	}
	if s == "" {
		return "Windows PC"
	}
	return s
}
