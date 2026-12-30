// SPDX-License-Identifier: MIT
// Bootstrap helper. Seed bytes arrive only on a private pipe from the local installer.
package main

import (
	"bytes"
	"encoding/base64"
	"fmt"
	"io"
	link "moonlink.local/link"
	"os"
)

func main() {
	in, e := io.ReadAll(io.LimitReader(os.Stdin, 128))
	if e != nil {
		os.Exit(1)
	}
	b, e := base64.StdEncoding.DecodeString(string(bytes.TrimSpace(in)))
	if e != nil {
		os.Exit(1)
	}
	id, e := link.NewID(b)
	if e != nil {
		os.Exit(1)
	}
	fmt.Println(id.ID)
}
