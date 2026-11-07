package speakermute

import (
	"errors"
	"fmt"
)

// All methods on these interfaces are called on Controller's COM thread.
type backend interface {
	defaultEndpoint() (endpoint, error)
	endpointByID(string) (endpoint, error)
	close()
}

type endpoint interface {
	id() string
	getMute() (bool, error)
	// The bool reports an actual transition (COM S_OK), not S_FALSE. This
	// prevents us from owning a mute applied concurrently by another client.
	setMute(bool) (bool, error)
	close()
}

type muteLease struct {
	endpoint endpoint
	changed  bool
}

type muteEngine struct {
	backend backend
	enabled bool
	muted   bool
	current *muteLease
	pending []*muteLease
}

func (e *muteEngine) refresh() error {
	restoreErr := e.restorePending()
	next, err := e.backend.defaultEndpoint()
	if err != nil {
		e.muted = false // We cannot assert that the current default is muted.
		return errors.Join(restoreErr, err)
	}
	if e.current != nil && e.current.endpoint.id() == next.id() {
		// Preserve the original-state lease, using a freshly activated object:
		// replugging or restarting audio can invalidate the previous object
		// without changing the stable endpoint ID.
		e.current.endpoint.close()
		e.current.endpoint = next
		muted, err := e.current.endpoint.getMute()
		e.muted = err == nil && muted
		if err == nil && !muted {
			// Do not fight the user's local volume controls. Since the
			// endpoint is already unmuted, no write is needed to restore it.
			e.current.endpoint.close()
			e.current = nil
			e.enabled = false
		}
		return errors.Join(restoreErr, err)
	}
	if e.current != nil {
		previous := e.current
		e.current = nil
		if err := e.restore(previous); err != nil {
			e.pending = append(e.pending, previous)
			restoreErr = errors.Join(restoreErr, err)
		}
	}
	e.muted = false
	// Do not overwrite the saved original state if an old device returns before
	// its restoration has succeeded. Keep retrying the original lease instead.
	for _, lease := range e.pending {
		if lease.endpoint.id() == next.id() {
			next.close()
			return errors.Join(restoreErr, errors.New("speaker mute is waiting for the previous endpoint to restore"))
		}
	}
	if len(e.pending) >= 16 {
		next.close()
		return errors.Join(restoreErr, errors.New("too many audio endpoints awaiting mute restoration"))
	}
	muted, err := next.getMute()
	if err != nil {
		next.close()
		return errors.Join(restoreErr, err)
	}
	lease := &muteLease{endpoint: next}
	if !muted {
		changed, err := next.setMute(true)
		if err != nil {
			next.close()
			return errors.Join(restoreErr, err)
		}
		lease.changed = changed
	}
	e.current = lease
	e.muted = true
	return restoreErr
}

func (e *muteEngine) restore(lease *muteLease) error {
	if !lease.changed {
		lease.endpoint.close()
		return nil
	}
	muted, err := lease.endpoint.getMute()
	if err != nil {
		// Devices that have been unplugged can invalidate their old COM
		// object. Reopen the same ID, never the new default, to restore.
		replacement, reopenErr := e.backend.endpointByID(lease.endpoint.id())
		if reopenErr != nil {
			return fmt.Errorf("restore speaker mute: %w", errors.Join(err, reopenErr))
		}
		lease.endpoint.close()
		lease.endpoint = replacement
		muted, err = replacement.getMute()
	}
	if err != nil {
		return fmt.Errorf("restore speaker mute: %w", err)
	}
	if muted {
		if _, err := lease.endpoint.setMute(false); err != nil {
			return fmt.Errorf("restore speaker mute: %w", err)
		}
	}
	lease.endpoint.close()
	return nil
}

func (e *muteEngine) restorePending() error {
	var all []error
	remaining := e.pending[:0]
	for _, lease := range e.pending {
		if err := e.restore(lease); err != nil {
			remaining = append(remaining, lease)
			all = append(all, err)
		}
	}
	e.pending = remaining
	return errors.Join(all...)
}

func (e *muteEngine) restoreAll() error {
	if e.current != nil {
		e.pending = append(e.pending, e.current)
		e.current = nil
	}
	e.muted = false
	return e.restorePending()
}

func (e *muteEngine) release() {
	if e.current != nil {
		e.current.endpoint.close()
	}
	for _, lease := range e.pending {
		lease.endpoint.close()
	}
	e.current = nil
	e.pending = nil
}
