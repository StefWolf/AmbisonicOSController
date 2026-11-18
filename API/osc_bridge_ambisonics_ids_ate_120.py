#!/usr/bin/env python3
"""Unity (Windows) -> OSC UDP 8000 -> MIDI IAC + IEM StereoEncoder OSC (Mac).
Short samples: /ambi/note source note velocity [duration].
Routing: 1..18 -> MIDI 1; 19->2, 20->3, 21->4; 30..39->2, 40..49->3, ... 120->11.
IEM UDP port = 9000 + source ID (1..21 and 30..120).
Held notes: /ambi/noteon source note [velocity]; /ambi/noteoff source note.
Aliases: /ambi/start and /ambi/stop. Keep /ambi/note for short one-shots.
Dependencies: python3 -m pip install python-osc mido python-rtmidi
"""
import argparse
import math
import threading
from pythonosc.dispatcher import Dispatcher
from pythonosc.osc_server import ThreadingOSCUDPServer
from pythonosc.udp_client import SimpleUDPClient
import mido

MAC_LISTEN_IP = '192.168.0.219'
PORT = 8000
MAX_SOURCES = 120
IEM_BASE_PORT = 9000
IEM_HOST = '127.0.0.1'
DEFAULT_NOTE_SECONDS = 0.06
# Unity coordinates relative to a FIXED room reference: X right, Y up, Z forward.
# This sign is a STARTING ASSUMPTION; verify using the IEM panner and physical speakers.
AZIMUTH_SIGN = -1

parser = argparse.ArgumentParser(description='Unity OSC -> REAPER IAC MIDI + IEM OSC')
parser.add_argument('--ip', default=MAC_LISTEN_IP, help='Mac local IP to bind OSC listener')
parser.add_argument('--port', type=int, default=PORT)
parser.add_argument('--midi', default='Driver IAC UnityToReaper')
parser.add_argument('--list-midi', action='store_true')
parser.add_argument('--dry-run', action='store_true', help='Show events without sending MIDI (IEM OSC still sent)')
parser.add_argument('--verbose-positions', action='store_true')
args = parser.parse_args()

if args.list_midi:
    print('MIDI output ports:')
    for name in mido.get_output_names(): print('  ', name)
    raise SystemExit(0)

midi_out = None
if not args.dry_run:
    outputs = mido.get_output_names()
    if args.midi not in outputs:
        raise SystemExit(f'MIDI output not found: {args.midi!r}\nAvailable: {outputs}\nUse --list-midi or --midi "EXACT NAME"')
    midi_out = mido.open_output(args.midi)

midi_lock = threading.Lock()
active_notes = {}  # (MIDI channel, note) -> generation; avoids stale note-offs
note_generation = 0
clients = {i: SimpleUDPClient(IEM_HOST, IEM_BASE_PORT+i) for i in list(range(1, 22)) + list(range(30, 121))}

def src_number(value):
    i = int(value)
    if i < 1 or i > MAX_SOURCES: raise ValueError('source must be 1..120')
    return i

def midi_send(msg):
    if args.dry_run:
        print('MIDI DRY RUN:', msg)
    else:
        with midi_lock: midi_out.send(msg)

def off_if_current(channel, note, generation):
    key = (channel, note)
    with midi_lock:
        if active_notes.get(key) != generation: return
        active_notes.pop(key, None)
        if not args.dry_run:
            midi_out.send(mido.Message('note_off', channel=channel, note=note, velocity=0))
    if args.dry_run: print('MIDI DRY RUN: note_off', channel+1, note)

def play_note(source, note, velocity=110, duration=DEFAULT_NOTE_SECONDS):
    source = src_number(source)
    note, velocity = int(note), int(velocity)
    if not (0 <= note <= 127 and 1 <= velocity <= 127): raise ValueError('invalid MIDI note or velocity')
    duration = float(duration)
    if not (0.01 <= duration <= 10): raise ValueError('duration must be 0.01..10 s')
    channel = midi_channel_for_source(source)
    key = (channel, note)
    global note_generation
    with midi_lock:
        note_generation += 1
        generation = note_generation
        active_notes[key] = generation
    midi_send(mido.Message('note_on', channel=channel, note=note, velocity=velocity))
    timer = threading.Timer(duration, off_if_current, (channel, note, generation))
    timer.daemon = True
    timer.start()
    print(f'NOTE source={source} MIDI_ch={channel+1} note={note} vel={velocity}')

def midi_channel_for_source(source):
    """Return zero-based MIDI channel; keep the existing 1..21 mappings."""
    source = src_number(source)
    if source <= 18:
        return 0  # MIDI channel 1: existing boids / sounds
    if source == 19:
        return 1  # MIDI channel 2: legacy instrument
    if source == 20:
        return 2  # MIDI channel 3: legacy instrument
    if source == 21:
        return 3  # MIDI channel 4: legacy instrument
    if 30 <= source <= 120:
        return 1 + (source - 30) // 10  # 30..39 -> MIDI 2, ... 120 -> MIDI 11
    raise ValueError(f'source {source} has no MIDI channel assigned (22..29 reserved)')

def start_sustained(source, note, velocity=110):
    source = src_number(source)
    note, velocity = int(note), int(velocity)
    if not (0 <= note <= 127 and 1 <= velocity <= 127):
        raise ValueError('invalid MIDI note or velocity')
    channel = midi_channel_for_source(source)
    key = (channel, note)
    global note_generation
    with midi_lock:
        # Invalidate any pending automatic note-off from a previous /ambi/note.
        note_generation += 1
        active_notes[key] = note_generation
        if not args.dry_run:
            # Ensure repeated starts do not leave hanging notes.
            midi_out.send(mido.Message('note_off', channel=channel, note=note, velocity=0))
            midi_out.send(mido.Message('note_on', channel=channel, note=note, velocity=velocity))
    if args.dry_run:
        print('MIDI DRY RUN: sustained note_on', channel+1, note, velocity)
    print(f'START source={source} MIDI_ch={channel+1} note={note} vel={velocity}')

def stop_sustained(source, note):
    source = src_number(source)
    note = int(note)
    if not 0 <= note <= 127:
        raise ValueError('invalid MIDI note')
    channel = midi_channel_for_source(source)
    key = (channel, note)
    with midi_lock:
        # Also invalidates any pending automatic note-off timer.
        active_notes.pop(key, None)
        if not args.dry_run:
            midi_out.send(mido.Message('note_off', channel=channel, note=note, velocity=0))
    if args.dry_run:
        print('MIDI DRY RUN: sustained note_off', channel+1, note)
    print(f'STOP source={source} MIDI_ch={channel+1} note={note}')

def handle_start(address, *values):
    try:
        if len(values) not in (2, 3):
            raise ValueError('expected source note [velocity]')
        start_sustained(*values)
    except (ValueError, TypeError) as e:
        print(f'INVALID {address}: {e}')

def handle_stop(address, *values):
    try:
        if len(values) != 2:
            raise ValueError('expected source note')
        stop_sustained(*values)
    except (ValueError, TypeError) as e:
        print(f'INVALID {address}: {e}')

def handle_note(address, *values):
    try:
        if len(values) < 3: raise ValueError('expected source note velocity [duration]')
        play_note(*values[:4])
    except (ValueError, TypeError) as e: print(f'INVALID {address}: {e}')

def handle_legacy_note(address, *values):
    try:
        if len(values) < 2: raise ValueError('expected note velocity [MIDI channel]')
        note, vel = values[:2]
        # Legacy /drum/noteon: optional third argument is source ID.
        source = int(values[2]) if len(values) > 2 else 1
        play_note(source, note, vel)
    except (ValueError, TypeError) as e: print(f'INVALID {address}: {e}')

def handle_legacy_drum(address, *values):
    try:
        play_note(1, 36 if address.endswith('kick') else 37, int(values[0]) if values else 110)
    except (ValueError, TypeError) as e: print(f'INVALID {address}: {e}')

def set_angles(source, azimuth, elevation):
    source = src_number(source)
    azimuth, elevation = float(azimuth), float(elevation)
    if not (math.isfinite(azimuth) and math.isfinite(elevation)): raise ValueError('nonfinite angle')
    azimuth = ((azimuth+180) % 360)-180
    elevation = max(-90, min(90, elevation))
    if source not in clients: raise ValueError(f"source {source} has no IEM OSC destination configured")
    clients[source].send_message('/StereoEncoder/azimuth', azimuth)
    clients[source].send_message('/StereoEncoder/elevation', elevation)
    if args.verbose_positions: print(f'POS source={source} az={azimuth:.1f} el={elevation:.1f} -> UDP {IEM_BASE_PORT+source}')

def handle_angles(address, *values):
    try:
        if len(values) != 3: raise ValueError('expected source azimuth elevation')
        set_angles(*values)
    except (ValueError, TypeError) as e: print(f'INVALID {address}: {e}')

def handle_position(address, *values):
    try:
        if len(values) != 4: raise ValueError('expected source x y z')
        source = src_number(values[0])
        x,y,z = map(float, values[1:])
        if not all(map(math.isfinite, (x,y,z))): raise ValueError('nonfinite coordinate')
        horizontal = math.hypot(x,z)
        if horizontal == 0 and y == 0: return
        az = AZIMUTH_SIGN * math.degrees(math.atan2(x,z))
        el = math.degrees(math.atan2(y,horizontal))
        set_angles(source, az, el)
    except (ValueError, TypeError) as e: print(f'INVALID {address}: {e}')

def heartbeat(address, *values): print('HEARTBEAT', values)

d = Dispatcher()
d.map('/ambi/note', handle_note)
d.map('/ambi/noteon', handle_start)
d.map('/ambi/noteoff', handle_stop)
d.map('/ambi/start', handle_start)
d.map('/ambi/stop', handle_stop)
d.map('/ambi/position', handle_position)
d.map('/ambi/angles', handle_angles)
d.map('/djembefola/note', handle_note)
d.map('/djembefola/start', handle_start)
d.map('/djembefola/stop', handle_stop)
d.map('/djembefola/position', handle_position)
d.map('/drum/noteon', handle_legacy_note)
d.map('/drum/kick', handle_legacy_drum)
d.map('/drum/snare', handle_legacy_drum)
d.map('/system/heartbeat', heartbeat)
try:
    server = ThreadingOSCUDPServer((args.ip, args.port), d)
except OSError as exc:
    raise SystemExit(f'Cannot bind OSC to {args.ip}:{args.port}: {exc}\nCheck that {args.ip} is assigned to this Mac. Use --ip 0.0.0.0 to listen on all interfaces.')
print(f'Listening OSC at {args.ip}:{args.port}/UDP; IEM 127.0.0.1:9001..9021 and 9030..9120')
print(f'MIDI: {args.midi if not args.dry_run else "DRY RUN"}; CTRL+C to stop')
try:
    server.serve_forever()
except KeyboardInterrupt:
    pass
finally:
    server.server_close()
    if midi_out: midi_out.close()
