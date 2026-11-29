# ASTER FL Studio Bridge 1.0

## Command transport

The WPF application writes one command at a time to the FL Studio MIDI-script bridge. Every command has a unique ID. The application waits up to eight seconds for a result carrying the same ID; stale results from previous commands are ignored.

- Commands are written through a temporary file and atomically moved into place.
- A process-wide semaphore serializes ASTER bridge commands.
- The script polls from FL Studio's `OnIdle` callback.
- The script writes a result containing the command ID, success flag, and message.
- A timeout is reported as unconfirmed, never as success.
- A script-reported error is shown separately from a missing response.

## Supported actions

- Start and stop playback; read back `transport.isPlaying()`.
- Set tempo and read it back through `mixer.getCurrentTempo()`.
- Read current tempo, playback state, pattern, channel count, selected channel, and plugin name when available.
- Set selected Channel Rack channel volume and pan; read values back.
- Mute/unmute the selected Channel Rack channel; read the mute state back.
- Add Channel Rack steps and verify each step with `channels.getGridBit()`.
- Write MIDI step pitch/velocity parameters and verify the corresponding Channel Rack steps exist. Pitch and velocity are not independently read back in this stage.
- Open FL Studio's Plugin Picker.
- Add arrangement markers. The bridge acknowledges the script call; marker existence is not independently read back in this stage.

## Instrument selection boundary

The documented MIDI scripting API exposes `ui.showPicker()` for opening the Plugin Picker and `plugins.getPluginName()` for reading an existing plugin name. It does not document a direct generator-channel creation call in the channel module. ASTER therefore opens the picker and lets the user choose the instrument; it does not claim that a plugin was added until a subsequent status read reports the channel.

## Safety

- Creating MIDI notes, rhythm steps, markers, and changing channel volume, pan, or mute requires an explicit confirmation in the WPF interface.
- Playback, stop, tempo, and status-read operations use the existing direct command path.
- A bridge response confirms what the script reports; it is not a blanket claim that the entire musical project is complete.
- Existing MIDI controller selection remains a user action.

## Official API reference

Implementation is based on the Image-Line FL Studio MIDI Scripting manual:
https://www.image-line.com/fl-studio-learning/fl-studio-online-manual/html/midi_scripting.htm

The manual documents `OnIdle`, `transport.start/stop/isPlaying`, `mixer.getCurrentTempo/setCurrentTempo`, Channel Rack step read/write functions, channel volume/pan/mute functions, `ui.showPicker`, and plugin-name lookup.

## Validation boundary

Automated tests validate command-result ID matching, malformed JSON rejection, and script-reported failure handling. The Windows CI can compile and publish the WPF application, but it cannot operate a live FL Studio session. Actual device-script selection, MIDI output, plugin selection, and audio playback must be verified on the user's computer.
