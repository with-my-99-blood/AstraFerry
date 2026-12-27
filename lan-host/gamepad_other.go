//go:build !windows

package main

import "errors"

const padSupported = false

func openPad() (padDevice, error) { return nil, errors.New("gamepad requires Windows") }
