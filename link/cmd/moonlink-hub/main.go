// SPDX-License-Identifier: MIT
package main

import (
	"encoding/pem"
	"flag"
	"fmt"
	link "moonlink.local/link"
	"os"
	"os/signal"
	"syscall"
)

func main() {
	file := flag.String("config", "moonlink.json", "persistent state file")
	owner := flag.String("owner", "", "first device's public ID")
	address := flag.String("endpoint", "", "public IPv4:port")
	bind := flag.String("bind", "0.0.0.0", "local IPv4 bind address")
	gateway := flag.Bool("https-only", false, "serve behind a local HTTPS proxy on port 443, with no VPS UDP listeners")
	flag.Parse()
	if len(flag.Args()) != 1 {
		fail("expected init, profile, certificate or serve")
	}
	switch flag.Arg(0) {
	case "init":
		if _, e := os.Lstat(*file); !os.IsNotExist(e) {
			fail("state already exists")
		}
		cfg, e := link.NewConfig(*address, *owner)
		if e != nil {
			fail(e)
		}
		if e = cfg.Save(*file); e != nil {
			fail(e)
		}
		p, _ := cfg.Profile()
		p.Gateway = *gateway
		fmt.Println(p.Code())
	case "profile", "certificate":
		cfg, e := link.ReadConfig(*file)
		if e != nil {
			fail(e)
		}
		p, _ := cfg.Profile()
		if flag.Arg(0) == "certificate" {
			if e = pem.Encode(os.Stdout, &pem.Block{Type: "CERTIFICATE", Bytes: p.Certificate}); e != nil {
				fail(e)
			}
			return
		}
		p.Gateway = *gateway
		fmt.Println(p.Code())
	case "serve":
		cfg, e := link.ReadConfig(*file)
		if e != nil {
			fail(e)
		}
		var h *link.Hub
		if *gateway {
			h, e = link.RunGateway(cfg, *file)
		} else {
			h, e = link.RunHub(cfg, *file, *bind)
		}
		if e != nil {
			fail(e)
		}
		defer h.Close()
		fmt.Println("MoonLink signaling and relay ready")
		term := make(chan os.Signal, 1)
		signal.Notify(term, os.Interrupt, syscall.SIGTERM)
		<-term
	default:
		fail("unknown subcommand")
	}
}
func fail(v any) { fmt.Fprintln(os.Stderr, v); os.Exit(1) }
