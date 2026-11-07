// Package speakermute temporarily mutes the default Windows playback endpoint.
// It never changes the playback device, volume level, or application volumes.
package speakermute

import (
	"errors"
	"runtime"
	"sync"
	"time"
)

var ErrClosed = errors.New("speaker mute controller is closed")

// State describes this controller's session option, rather than Windows' entire
// volume configuration. Muted is true when the active endpoint is confirmed
// muted or a mute change still awaits restoration. Error is empty after a
// successful operation or refresh.
type State struct {
	Enabled bool
	Muted   bool
	Error   string
}

// Controller owns its COM objects on one Windows thread. It is safe to call its
// public methods concurrently. Call Close when the remote session ends.
type Controller struct {
	mu       sync.Mutex
	closed   bool
	closeErr error
	requests chan command
	done     chan struct{}
	stateMu  sync.RWMutex
	state    State
	changes  chan State
}

type command struct {
	enabled bool
	close   bool
	result  chan error
}

// New creates an inactive controller. It does not open or change an audio device
// until SetMuted(true). Default-device changes are checked every 500 ms while
// enabled; endpoints muted by this controller are restored when switching away.
func New() *Controller {
	return newController(newPlatformBackend, 500*time.Millisecond)
}

func newController(open func() (backend, error), interval time.Duration) *Controller {
	c := &Controller{requests: make(chan command), changes: make(chan State, 1), done: make(chan struct{})}
	go c.run(open, interval)
	return c
}

// SetMuted enables the session mute option, or restores the endpoint's original
// mute setting. A previously muted endpoint stays muted when this option ends.
// A user's manual unmute takes precedence and disables the session option.
func (c *Controller) SetMuted(enabled bool) error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if c.closed {
		return ErrClosed
	}
	cmd := command{enabled: enabled, result: make(chan error, 1)}
	c.requests <- cmd
	return <-cmd.result
}

// Close restores changes and releases COM objects. It retries temporary restore
// failures briefly. A removed or failed audio device can prevent restoration;
// the error is returned to the caller instead of claiming it succeeded.
func (c *Controller) Close() error {
	c.mu.Lock()
	defer c.mu.Unlock()
	if c.closed {
		return c.closeErr
	}
	c.closed = true
	cmd := command{close: true, result: make(chan error, 1)}
	c.requests <- cmd
	c.closeErr = <-cmd.result
	<-c.done
	return c.closeErr
}

func (c *Controller) State() State {
	c.stateMu.RLock()
	defer c.stateMu.RUnlock()
	return c.state
}

// Changes returns a stream of the latest state. Slow consumers may skip old
// states. It closes after Close has completed; consuming it is optional.
func (c *Controller) Changes() <-chan State { return c.changes }

func (c *Controller) publish(state State) {
	c.stateMu.Lock()
	changed := c.state != state
	c.state = state
	c.stateMu.Unlock()
	if !changed {
		return
	}
	select {
	case c.changes <- state:
	default:
		select {
		case <-c.changes:
		default:
		}
		c.changes <- state
	}
}

func (c *Controller) run(open func() (backend, error), interval time.Duration) {
	runtime.LockOSThread()
	defer runtime.UnlockOSThread()
	defer close(c.done)
	defer close(c.changes)
	ticker := time.NewTicker(interval)
	defer ticker.Stop()
	var engine muteEngine
	defer func() {
		if engine.backend != nil {
			engine.release()
			engine.backend.close()
		}
	}()
	status := func(err error) {
		state := State{Enabled: engine.enabled, Muted: engine.muted || len(engine.pending) != 0 ||
			(engine.current != nil && engine.current.changed)}
		if err != nil {
			state.Error = err.Error()
		}
		c.publish(state)
	}
	for {
		select {
		case cmd := <-c.requests:
			if cmd.close {
				engine.enabled = false
				var err error
				for attempt := 0; attempt < 3; attempt++ {
					err = engine.restoreAll()
					if err == nil {
						break
					}
					if attempt < 2 {
						time.Sleep(100 * time.Millisecond)
					}
				}
				status(err)
				cmd.result <- err
				return
			}
			if cmd.enabled && engine.backend == nil {
				var err error
				engine.backend, err = open()
				if err != nil {
					status(err)
					cmd.result <- err
					continue
				}
			}
			engine.enabled = cmd.enabled
			var err error
			if cmd.enabled {
				err = engine.refresh()
				// Failed initial activation must not silently mute a device
				// later after the UI has already reported an error.
				if engine.current == nil {
					engine.enabled = false
				}
			} else {
				err = engine.restoreAll()
			}
			status(err)
			cmd.result <- err
		case <-ticker.C:
			if engine.enabled {
				status(engine.refresh())
			} else if len(engine.pending) != 0 {
				status(engine.restoreAll())
			}
		}
	}
}
