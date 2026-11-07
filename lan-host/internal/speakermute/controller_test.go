package speakermute

import (
	"errors"
	"sync"
	"testing"
	"time"
)

// These tests never instantiate Windows COM or change the user's audio device.
type fakeDevice struct {
	muted              bool
	readErr            error
	muteErr, unmuteErr error
	writes             []bool
	muteRace           bool
}

type fakeBackend struct {
	mu         sync.Mutex
	devices    map[string]*fakeDevice
	defaultID  string
	defaultErr error
	closed     bool
	openRefs   int
}

type fakeEndpoint struct {
	owner   *fakeBackend
	name    string
	closed  bool
	invalid bool
}

func (b *fakeBackend) defaultEndpoint() (endpoint, error) {
	b.mu.Lock()
	defer b.mu.Unlock()
	if b.defaultErr != nil {
		return nil, b.defaultErr
	}
	return b.open(b.defaultID)
}

func (b *fakeBackend) endpointByID(id string) (endpoint, error) {
	b.mu.Lock()
	defer b.mu.Unlock()
	return b.open(id)
}

func (b *fakeBackend) open(id string) (endpoint, error) {
	if b.devices[id] == nil {
		return nil, errors.New("device removed")
	}
	b.openRefs++
	return &fakeEndpoint{owner: b, name: id}, nil
}

func (b *fakeBackend) close() {
	b.mu.Lock()
	defer b.mu.Unlock()
	b.closed = true
}

func (d *fakeEndpoint) id() string { return d.name }
func (d *fakeEndpoint) getMute() (bool, error) {
	d.owner.mu.Lock()
	defer d.owner.mu.Unlock()
	if d.closed {
		panic("using released endpoint")
	}
	if d.invalid {
		return false, errors.New("stale endpoint object")
	}
	device := d.owner.devices[d.name]
	if device == nil {
		return false, errors.New("device removed")
	}
	return device.muted, device.readErr
}

func (d *fakeEndpoint) setMute(muted bool) (bool, error) {
	d.owner.mu.Lock()
	defer d.owner.mu.Unlock()
	if d.closed {
		panic("using released endpoint")
	}
	device := d.owner.devices[d.name]
	if device == nil {
		return false, errors.New("device removed")
	}
	err := device.unmuteErr
	if muted {
		err = device.muteErr
	}
	if err != nil {
		return false, err
	}
	if muted && device.muteRace {
		device.muted = true // Another volume client wins just before this write.
		device.muteRace = false
	}
	changed := device.muted != muted
	device.writes = append(device.writes, muted)
	device.muted = muted
	return changed, nil
}

func (d *fakeEndpoint) close() {
	d.owner.mu.Lock()
	defer d.owner.mu.Unlock()
	if d.closed {
		panic("endpoint released twice")
	}
	d.closed = true
	d.owner.openRefs--
}

func newFakeBackend(muted bool) *fakeBackend {
	return &fakeBackend{devices: map[string]*fakeDevice{"speakers": {muted: muted}}, defaultID: "speakers"}
}

func TestMuteRestorePreservesPreexistingState(t *testing.T) {
	for _, original := range []bool{false, true} {
		t.Run(map[bool]string{false: "audible", true: "already-muted"}[original], func(t *testing.T) {
			b := newFakeBackend(original)
			e := muteEngine{backend: b, enabled: true}
			if err := e.refresh(); err != nil {
				t.Fatal(err)
			}
			if !e.muted || !b.devices["speakers"].muted {
				t.Fatal("endpoint was not muted")
			}
			if err := e.refresh(); err != nil {
				t.Fatal(err)
			}
			if err := e.restoreAll(); err != nil {
				t.Fatal(err)
			}
			if b.devices["speakers"].muted != original {
				t.Fatal("original mute setting lost")
			}
			wantWrites := 2
			if original {
				wantWrites = 0
			}
			if len(b.devices["speakers"].writes) != wantWrites {
				t.Fatal("preexisting state was overwritten or repeated refresh wrote mute again")
			}
			if b.openRefs != 0 {
				t.Fatalf("leaked %d endpoint references", b.openRefs)
			}
		})
	}
}

func TestDefaultChangeRestoresOldAndMutesNew(t *testing.T) {
	b := newFakeBackend(false)
	b.devices["headphones"] = &fakeDevice{}
	e := muteEngine{backend: b, enabled: true}
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	b.defaultID = "headphones"
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	if b.devices["speakers"].muted || !b.devices["headphones"].muted {
		t.Fatal("default switch did not restore old and mute new endpoint")
	}
	if err := e.restoreAll(); err != nil {
		t.Fatal(err)
	}
	if b.devices["headphones"].muted || b.openRefs != 0 {
		t.Fatal("new endpoint was not restored/released")
	}
}

func TestFreshObjectForSameEndpointRetainsOriginalState(t *testing.T) {
	b := newFakeBackend(false)
	e := muteEngine{backend: b, enabled: true}
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	e.current.endpoint.(*fakeEndpoint).invalid = true // Audio service invalidates old interface.
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	if !e.enabled || !e.muted {
		t.Fatal("same-ID endpoint did not recover")
	}
	if err := e.restoreAll(); err != nil {
		t.Fatal(err)
	}
	if b.devices["speakers"].muted || b.openRefs != 0 {
		t.Fatal("fresh activation lost the original state or leaked references")
	}
}

func TestConcurrentMuteByAnotherClientIsNotOwned(t *testing.T) {
	b := newFakeBackend(false)
	b.devices["speakers"].muteRace = true
	e := muteEngine{backend: b, enabled: true}
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	if e.current.changed {
		t.Fatal("S_FALSE incorrectly marked someone else's mute as ours")
	}
	if err := e.restoreAll(); err != nil {
		t.Fatal(err)
	}
	if !b.devices["speakers"].muted || b.openRefs != 0 {
		t.Fatal("another client's mute was overwritten")
	}
}

func TestManualUnmuteTakesPrecedence(t *testing.T) {
	b := newFakeBackend(false)
	e := muteEngine{backend: b, enabled: true}
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	b.devices["speakers"].muted = false // The local user unmutes in Windows.
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	if e.enabled || e.muted || e.current != nil {
		t.Fatal("session mute fought a local unmute")
	}
	if len(b.devices["speakers"].writes) != 1 || b.openRefs != 0 {
		t.Fatal("manual unmute caused an extra write or leaked a reference")
	}
}

func TestFailedInitialMuteDoesNotOwnOrRestoreEndpoint(t *testing.T) {
	b := newFakeBackend(false)
	b.devices["speakers"].muteErr = errors.New("mute denied")
	e := muteEngine{backend: b, enabled: true}
	if err := e.refresh(); err == nil {
		t.Fatal("expected mute failure")
	}
	if e.current != nil || b.openRefs != 0 || e.muted {
		t.Fatal("failed mute retained ownership")
	}
	if err := e.restoreAll(); err != nil {
		t.Fatal(err)
	}
	if len(b.devices["speakers"].writes) != 0 {
		t.Fatal("failed activation caused a restore write")
	}
}

func TestRestoreFailureCanBeRetriedWithoutLosingOriginalState(t *testing.T) {
	b := newFakeBackend(false)
	e := muteEngine{backend: b, enabled: true}
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	b.devices["speakers"].unmuteErr = errors.New("temporarily busy")
	if err := e.restoreAll(); err == nil {
		t.Fatal("restore failure was hidden")
	}
	if len(e.pending) != 1 || b.openRefs != 1 {
		t.Fatal("restore ownership discarded too early")
	}
	b.devices["speakers"].unmuteErr = nil
	if err := e.restoreAll(); err != nil {
		t.Fatal(err)
	}
	if len(e.pending) != 0 || b.devices["speakers"].muted || b.openRefs != 0 {
		t.Fatal("retry did not restore original state")
	}
}

func TestRemovedEndpointRestoresWhenItReturns(t *testing.T) {
	b := newFakeBackend(false)
	b.devices["headphones"] = &fakeDevice{}
	e := muteEngine{backend: b, enabled: true}
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	original := b.devices["speakers"]
	delete(b.devices, "speakers")
	b.defaultID = "headphones"
	if err := e.refresh(); err == nil {
		t.Fatal("missing old endpoint restoration was not reported")
	}
	if !b.devices["headphones"].muted || len(e.pending) != 1 {
		t.Fatal("new default not muted while removed device retained for restoration")
	}
	b.devices["speakers"] = original
	if err := e.refresh(); err != nil {
		t.Fatal(err)
	}
	if original.muted || len(e.pending) != 0 {
		t.Fatal("returned device was not restored")
	}
	if err := e.restoreAll(); err != nil {
		t.Fatal(err)
	}
	if b.openRefs != 0 {
		t.Fatal("references leaked")
	}
}

func TestControllerLazyOpenErrorsAndIdempotentClose(t *testing.T) {
	count := 0
	c := newController(func() (backend, error) {
		count++
		return nil, errors.New("no playback endpoint")
	}, time.Hour)
	if err := c.SetMuted(false); err != nil {
		t.Fatal(err)
	}
	if count != 0 {
		t.Fatal("inactive controller touched the audio system")
	}
	if err := c.SetMuted(true); err == nil {
		t.Fatal("activation error was lost")
	}
	if state := c.State(); state.Enabled || state.Muted || state.Error == "" {
		t.Fatalf("bad error state: %+v", state)
	}
	if err := c.Close(); err != nil {
		t.Fatal(err)
	}
	if err := c.Close(); err != nil {
		t.Fatal(err)
	}
	if err := c.SetMuted(true); !errors.Is(err, ErrClosed) {
		t.Fatal("closed controller accepted commands")
	}
}

func TestControllerReportsAndRetriesFailedRestoration(t *testing.T) {
	b := newFakeBackend(false)
	c := newController(func() (backend, error) { return b, nil }, time.Hour)
	if err := c.SetMuted(true); err != nil {
		t.Fatal(err)
	}
	b.mu.Lock()
	b.devices["speakers"].unmuteErr = errors.New("restore blocked")
	b.mu.Unlock()
	if err := c.SetMuted(false); err == nil {
		t.Fatal("restore error was hidden")
	}
	if state := c.State(); state.Enabled || !state.Muted || state.Error == "" {
		t.Fatalf("pending mute not reported: %+v", state)
	}
	b.mu.Lock()
	b.devices["speakers"].unmuteErr = nil
	b.mu.Unlock()
	if err := c.SetMuted(false); err != nil {
		t.Fatal(err)
	}
	if state := c.State(); state.Enabled || state.Muted || state.Error != "" {
		t.Fatalf("retry did not clear state: %+v", state)
	}
	if err := c.Close(); err != nil {
		t.Fatal(err)
	}
	if !b.closed || b.openRefs != 0 || b.devices["speakers"].muted {
		t.Fatal("close did not finish restoring/releasing backend")
	}
}

func TestControllerFollowsEndpointChangeAndRestoresOnClose(t *testing.T) {
	b := newFakeBackend(false)
	b.devices["headphones"] = &fakeDevice{}
	c := newController(func() (backend, error) { return b, nil }, 5*time.Millisecond)
	defer c.Close()
	if err := c.SetMuted(true); err != nil {
		t.Fatal(err)
	}
	b.mu.Lock()
	b.defaultID = "headphones"
	b.mu.Unlock()
	deadline := time.Now().Add(time.Second)
	for {
		b.mu.Lock()
		changed := !b.devices["speakers"].muted && b.devices["headphones"].muted
		b.mu.Unlock()
		if changed {
			break
		}
		if time.Now().After(deadline) {
			t.Fatal("default-device change was not followed")
		}
		time.Sleep(time.Millisecond)
	}
	if err := c.Close(); err != nil {
		t.Fatal(err)
	}
	b.mu.Lock()
	defer b.mu.Unlock()
	if b.devices["headphones"].muted || !b.closed || b.openRefs != 0 {
		t.Fatal("Close did not restore and release")
	}
}
