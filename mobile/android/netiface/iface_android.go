// SPDX-License-Identifier: MIT
// Android adapter for the two address enumeration calls used by Pion stdnet.
// Use the public bionic getifaddrs API (API 24+) and only the IPv4 addresses
// supported by MoonLink ICE. No private Go runtime symbols or hardware IDs.
package anet

/*
#include <ifaddrs.h>
#include <net/if.h>
#include <netinet/in.h>
#include <stdlib.h>

static int usable(struct ifaddrs *i) {
    return i->ifa_name && i->ifa_addr && i->ifa_addr->sa_family == AF_INET;
}
static void *ipv4(struct sockaddr *a) { return &((struct sockaddr_in*)a)->sin_addr; }
*/
import "C"

import (
	"errors"
	"net"
)

func enumerate() ([]net.Interface, map[string][]net.Addr, error) {
	var head *C.struct_ifaddrs
	if rc, err := C.getifaddrs(&head); rc != 0 {
		return nil, nil, err
	}
	defer C.freeifaddrs(head)
	var all []net.Interface
	addr := map[string][]net.Addr{}
	for i := head; i != nil; i = i.ifa_next {
		if C.usable(i) == 0 {
			continue
		}
		name := C.GoString(i.ifa_name)
		if _, ok := addr[name]; !ok {
			flags := net.Flags(0)
			if i.ifa_flags&C.IFF_UP != 0 {
				flags |= net.FlagUp
			}
			if i.ifa_flags&C.IFF_RUNNING != 0 {
				flags |= net.FlagRunning
			}
			if i.ifa_flags&C.IFF_LOOPBACK != 0 {
				flags |= net.FlagLoopback
			}
			if i.ifa_flags&C.IFF_MULTICAST != 0 {
				flags |= net.FlagMulticast
			}
			if i.ifa_flags&C.IFF_BROADCAST != 0 {
				flags |= net.FlagBroadcast
			}
			if i.ifa_flags&C.IFF_POINTOPOINT != 0 {
				flags |= net.FlagPointToPoint
			}
			index := int(C.if_nametoindex(i.ifa_name))
			if index == 0 {
				continue
			}
			all = append(all, net.Interface{Index: index, Name: name, Flags: flags})
		}
		mask := net.CIDRMask(32, 32)
		if i.ifa_netmask != nil && i.ifa_netmask.sa_family == C.AF_INET {
			mask = net.IPMask(C.GoBytes(C.ipv4(i.ifa_netmask), 4))
		}
		addr[name] = append(addr[name], &net.IPNet{IP: net.IP(C.GoBytes(C.ipv4(i.ifa_addr), 4)), Mask: mask})
	}
	return all, addr, nil
}
func Interfaces() ([]net.Interface, error) {
	all, _, err := enumerate()
	return all, err
}
func InterfaceAddrsByInterface(i *net.Interface) ([]net.Addr, error) {
	if i == nil {
		return nil, errors.New("missing network interface")
	}
	_, addr, err := enumerate()
	return addr[i.Name], err
}
