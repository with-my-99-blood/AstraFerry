// Build-only utility. Keep the host's runtime dependencies separate.
package main

import (
	"fmt"
	"os"
	"strconv"
	"strings"

	"github.com/tc-hib/winres"
	"github.com/tc-hib/winres/version"
)

func main() {
	if len(os.Args) != 5 {
		panic("usage: winres <program> <version> <numeric-version> <out>")
	}
	name, ver := os.Args[1], os.Args[2]
	var vi version.Info
	for i, p := range strings.Split(os.Args[3], ".") {
		n, err := strconv.ParseUint(p, 10, 16)
		if err != nil {
			panic(err)
		}
		vi.FileVersion[i], vi.ProductVersion[i] = uint16(n), uint16(n)
	}
	vi.Set(0x409, version.ProductName, "AstraFerry")
	vi.Set(0x409, version.CompanyName, "AstraFerry contributors")
	vi.Set(0x409, version.ProductVersion, ver)
	vi.Set(0x409, version.FileVersion, os.Args[3])
	vi.Set(0x409, version.FileDescription, fmt.Sprintf("AstraFerry %s", name))
	vi.Set(0x409, version.OriginalFilename, name+".exe")
	var rs winres.ResourceSet
	rs.SetVersionInfo(vi)
	out, err := os.Create(os.Args[4])
	if err != nil {
		panic(err)
	}
	if err = rs.WriteObject(out, winres.ArchAMD64); err != nil {
		panic(err)
	}
	if err = out.Close(); err != nil {
		panic(err)
	}
}
