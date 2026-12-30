//go:build moonlinktest

package main

import link "moonlink.local/link"

func setupTest(n *link.Node) { n.LoopbackTest = true; n.TestPort = 53689 }
