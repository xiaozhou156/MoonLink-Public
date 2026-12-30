//go:build (android || ios) && cgo

// SPDX-License-Identifier: MIT
// Build as c-shared on Android and c-archive on Apple platforms.
package main

/*
#include <stdlib.h>
*/
import "C"

import (
	"moonlink.local/link/mobile"
	"sync"
	"unsafe"
)

var (
	mu     sync.Mutex
	engine *mobile.Controller
	serial uint64
)

// Each start creates a new generation. A late worker cannot stop or issue a
// command to a new foreground session after rotation / returning to the app.
//
//export MLStart
func MLStart(seed *C.uchar, size C.int, profile *C.char, name *C.char) C.longlong {
	if seed == nil || size != 32 || profile == nil || name == nil {
		return 0
	}
	key := C.GoBytes(unsafe.Pointer(seed), size)
	defer clear(key)
	mu.Lock()
	defer mu.Unlock()
	if engine != nil {
		engine.Close()
		engine = nil
	}
	c, err := mobile.Start(key, C.GoString(profile), C.GoString(name))
	if err != nil {
		return 0
	}
	serial++
	engine = c
	return C.longlong(serial)
}

func lookup(token C.longlong) *mobile.Controller {
	mu.Lock()
	defer mu.Unlock()
	if token == 0 || uint64(token) != serial {
		return nil
	}
	return engine
}

//export MLSend
func MLSend(token C.longlong, data *C.char) C.int {
	if c := lookup(token); c != nil && data != nil && c.Send([]byte(C.GoString(data))) {
		return 1
	}
	return 0
}

//export MLNext
func MLNext(token C.longlong) *C.char {
	if c := lookup(token); c != nil {
		if b := c.Next(); len(b) > 0 {
			return C.CString(string(b))
		}
	}
	return nil
}

//export MLFree
func MLFree(p *C.char) { C.free(unsafe.Pointer(p)) }

//export MLStop
func MLStop(token C.longlong) {
	mu.Lock()
	defer mu.Unlock()
	if engine != nil && uint64(token) == serial {
		engine.Close()
		engine = nil
	}
}

func main() {}
