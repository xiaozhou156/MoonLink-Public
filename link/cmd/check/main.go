// SPDX-License-Identifier: MIT
// Connectivity check with an ephemeral, non-member device. It never requests
// admission, enables sharing, changes the device roster or relays user data.
package main

import (
	"context"
	"fmt"
	"github.com/pion/stun/v4"
	link "moonlink.local/link"
	"os"
	"time"
)

func probe(endpoint string) bool {
	c, err := stun.Dial("udp4", endpoint)
	if err != nil {
		return false
	}
	defer c.Close()
	ok := false
	err = c.Do(stun.MustBuild(stun.TransactionID, stun.BindingRequest), func(ev stun.Event) {
		if ev.Error != nil {
			return
		}
		var mapped stun.XORMappedAddress
		ok = mapped.GetFrom(ev.Message) == nil && mapped.Port > 0
	})
	return err == nil && ok
}
func main() {
	if len(os.Args) != 2 {
		fmt.Fprintln(os.Stderr, "usage: check MoonLink.network")
		os.Exit(2)
	}
	data, e := os.ReadFile(os.Args[1])
	if e != nil {
		fmt.Fprintln(os.Stderr, "cannot read profile")
		os.Exit(2)
	}
	p, e := link.ParseProfile(string(data))
	if e != nil {
		fmt.Fprintln(os.Stderr, "invalid profile")
		os.Exit(2)
	}
	id, e := link.NewID(link.NewSeed())
	if e != nil {
		fmt.Fprintln(os.Stderr, "cannot create temporary ID")
		os.Exit(2)
	}
	n := link.Node{Identity: id, Name: "MoonLink network check", Profile: p}
	ctx, cancel := context.WithTimeout(context.Background(), 18*time.Second)
	defer cancel()
	start := time.Now()
	ok := false
	n.Run(ctx, make(chan link.Command), func(v link.Event) {
		ok = v.Kind == "unregistered"
		cancel()
	})
	if !ok {
		fmt.Fprintln(os.Stderr, "signaling service not authenticated")
		os.Exit(1)
	}
	fmt.Println("Signaling authenticated, unknown device denied membership:", time.Since(start).Round(time.Millisecond))
	targets := []string{p.Endpoint}
	if p.Gateway {
		targets = link.PublicSTUN()
	}
	done := make(chan bool, len(targets))
	for _, t := range targets {
		go func() { done <- probe(t) }()
	}
	good := 0
	for range targets {
		if <-done {
			good++
		}
	}
	fmt.Printf("STUN binding succeeded on %d of %d endpoints. An HTTPS relay is available even if these probes fail.\n", good, len(targets))
}
