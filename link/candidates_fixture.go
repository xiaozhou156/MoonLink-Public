//go:build moonlinktest

// SPDX-License-Identifier: MIT
package link

import "os"

// Model a network where UDP checks cannot reach the other endpoint.
// Does not change any OS or cloud firewall settings.
func advertiseCandidates() bool {
	_, err := os.Stat("fixture-block-ice")
	return os.IsNotExist(err)
}
