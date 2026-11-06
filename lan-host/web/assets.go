// Package web embeds the controller for the LAN host and rendezvous service.
package web

import "embed"

//go:embed *.html *.css *.js *.webmanifest icons/*
var Assets embed.FS
