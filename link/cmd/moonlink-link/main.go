// SPDX-License-Identifier: MIT
// Started only by the desktop UI. No listener or session without its input pipe.
package main

import (
	"bufio"
	"context"
	"encoding/json"
	link "moonlink.local/link"
	"os"
)

type start struct {
	PublicID bool   `json:"publicId"`
	Seed     []byte `json:"seed"`
	Name     string `json:"name"`
	Profile  string `json:"profile"`
}

func main() {
	input := bufio.NewScanner(os.Stdin)
	if !input.Scan() {
		return
	}
	var initial start
	if json.Unmarshal(input.Bytes(), &initial) != nil {
		return
	}
	id, e := link.NewID(initial.Seed)
	clear(initial.Seed)
	if e != nil {
		return
	}
	if initial.PublicID {
		json.NewEncoder(os.Stdout).Encode(id.ID)
		return
	}
	profile, e := link.ParseProfile(initial.Profile)
	if e != nil {
		return
	}
	node := link.Node{Identity: id, Name: initial.Name, Profile: profile}
	setupTest(&node)
	run(node, input)
}
func run(node link.Node, input *bufio.Scanner) {
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	commands := make(chan link.Command, 16)
	go func() {
		defer cancel()
		for input.Scan() {
			var cmd link.Command
			if json.Unmarshal(input.Bytes(), &cmd) != nil {
				continue
			}
			select {
			case <-ctx.Done():
				return
			case commands <- cmd:
			}
		}
	}()
	enc := json.NewEncoder(os.Stdout)
	node.Run(ctx, commands, func(e link.Event) {
		if enc.Encode(e) != nil {
			cancel()
		}
	})
}
