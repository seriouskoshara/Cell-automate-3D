"""Rebuild the in-game Cubic Rot edit and preview. Python 3, numpy, scipy."""
import gzip
import hashlib
import json
import shutil
import wave
import xml.etree.ElementTree as ET
from copy import deepcopy
from pathlib import Path

import numpy as np
from scipy import signal
from scipy.io import wavfile

PROJECT = Path(__file__).resolve().parent
ASSETS = PROJECT.parent / 'Assets'
GAME = ASSETS / 'Resources/AdaptiveMusic'
ORIGINAL = ASSETS / 'music/Cubic Rot.wav'
STEMS = PROJECT / 'Samples/Stems/02 Cubic Rot'
RATE = 48000
BAR = round(RATE * 240 / 98)
# One common integer grid for all loops, including after several hundred bars.
BEAT = BAR / 4
STATES = ('Still', 'Growth', 'Pressure', 'Peak')
NAMES = ('Haze', 'Motif', 'Ticks', 'Bass', 'Pulse', 'Tops', 'Lead')
# Post-fader trims are shared by all stems within one state.
GAINS = {
    'Still':    [1, .76, .10, 0,   0,   0,   0],
    'Growth':   [1, .93, .76, .58, .12, 0,   0],
    'Pressure': [.8, .70, .44, .91, .70, .56, .26],
    'Peak':     [.5, .28, .12, 1,   1,   1,   1]
}
TRIMS = [-5.1, -4.85, -3.33, -3.32]


def read_source():
    digest = hashlib.sha256(ORIGINAL.read_bytes()).hexdigest()
    assert digest == '81bcbb1cd9f0316a9aa7eb3cb29aa7e87cbefb6c6722a9def2dbc5ef849ede7a'
    with wave.open(str(ORIGINAL), 'rb') as f:
        assert (f.getframerate(), f.getnchannels(), f.getsampwidth()) == (RATE, 2, 2)
        pcm = np.frombuffer(f.readframes(f.getnframes()), '<i2').reshape(-1, 2)
    residual = pcm.astype(np.int32) << 8
    tracks = []
    for name in ('Bed', 'Bass', 'Pulse', 'Detail', 'Tops'):
        rate, data = wavfile.read(next(STEMS.glob(f'?? Rot {name}.wav')))
        assert rate == RATE and data.shape == pcm.shape and data.dtype == np.int32
        data = data >> 8
        residual -= data
        tracks.append(data)
    # Restore the 24-bit rounding residual on the bed. The integer sum is exact.
    assert np.abs(residual).max() <= 4
    tracks[0] += residual
    return [t.astype(np.float32) / (1 << 23) for t in tracks]


def write_wav(path, samples):
    path.parent.mkdir(exist_ok=True, parents=True)
    data = np.rint(samples * (1 << 23)).astype('<i4')
    assert data.min() >= -(1 << 23) and data.max() < (1 << 23), path
    with wave.open(str(path), 'wb') as f:
        f.setparams((2, 3, RATE, len(data), 'NONE', 'not compressed'))
        f.writeframes(data.view('u1').reshape(-1, 4)[:, :3].tobytes())


def splice(source, phrases, overlap=.035):
    """Bar numbers start at zero. Blend into the pre-roll, keeping attacks intact."""
    n = round(overlap * RATE)
    t = np.linspace(0, np.pi / 2, n, dtype=np.float32)[:, None]
    result = np.empty((sum(bars for _, bars, _ in phrases) * BAR, 2), np.float32)
    pos = 0
    for start, bars, gain in phrases:
        i = start * BAR + round(.005 * RATE)
        result[pos:pos + bars * BAR] = source[i:i + bars * BAR] * gain
        pos += bars * BAR
    pos = len(result)
    for start, bars, gain in phrases:
        i = start * BAR + round(.005 * RATE)
        tail = result[pos-n:pos]
        tail *= np.cos(t)
        tail[-min(n, i):] += source[max(0, i-n):i] * gain * np.sin(t[-min(n, i):])
        pos = (pos % len(result)) + bars * BAR
    return result


def filtered(x, low, high):
    sos = signal.butter(2, (low, high), fs=RATE, btype='bandpass', output='sos')
    # Supply real loop history and lookahead at the wrap point.
    padded = np.concatenate([x[-RATE:], x, x[:RATE]])
    return signal.sosfiltfilt(sos, padded, axis=0)[RATE:-RATE].astype(np.float32)


def echoes(x, taps):
    out = x.copy()
    for beats, gain in taps:
        out += gain * np.roll(x[:, ::-1], round(beats * BEAT), axis=0)
    return out


def arrange(tracks):
    bed, bass, pulse, detail, tops = tracks
    # Long shadows of the flute. One octave down, with a quiet reversed answer.
    air = splice(bed + .32 * detail, [(2, 4, .94), (52, 4, 1), (6, 2, .92)], .38)
    air = signal.resample_poly(air, 2, 1, axis=0, padtype='wrap')
    air += .34 * np.roll(air[::-1, ::-1], 3 * BAR, axis=0)
    air = filtered(air, 55, 980)
    air = echoes(air, [(.75, .41), (1.5, .3), (2.25, .24), (3.5, .18), (5, .12)])
    # Keep space between statements of the high tune.
    motif = splice(bed + .60 * detail, [
        (0, 4, .74), (40, 4, 1.15), (52, 4, .68),
        (32, 4, .72), (4, 4, .66), (56, 2, .97), (58, 2, .86)], .12)
    motif = echoes(filtered(motif, 210, 5100), [(.75, .24), (1.5, .12), (2.25, .08)])
    ticks = splice(tops, [(32, 3, 1.3), (35, 1, .7), (0, 4, .95), (52, 4, .83)])
    ticks = echoes(filtered(ticks, 210, 8500), [(.75, .14)])
    # Lock the changes of bass pattern to both drum bands.
    rhythm = [(8, 8), (40, 8), (16, 4), (61, 4), (24, 6), (65, 2)]

    def rhythm_edit(stem, weights):
        return splice(stem, [(i, n, g) for (i, n), g in zip(rhythm, weights)], .024)

    sub = rhythm_edit(bass, [.72, 1, .92, .96, .90, 1])
    kick = rhythm_edit(pulse, [1.32, .88, 1.10, .79, 1, .76])
    kit = rhythm_edit(tops, [1.05, .91, 1, 1, .94, .94])
    lead = splice(.75 * bed + detail, [
        (20, 4, .90), (24, 4, .93), (44, 4, 1.17), (28, 4, .88)], .065)
    lead = echoes(filtered(lead, 300, 9700), [(.75, .17), (1.5, .09)])
    return [air, motif, ticks, sub, kick, kit, lead]


def render_game(loops):
    layers = []
    for index, (name, x) in enumerate(zip(NAMES, loops), 1):
        assert len(x) % BAR == 0
        filename = f'{index:02} Rot {name}'
        print(name, len(x) // BAR, 'bars, peak', round(float(abs(x).max()), 4))
        write_wav(GAME / (filename + '.wav'), x)
        layers.append(dict(clip=filename, bars=len(x) // BAR))
    catalog = dict(title='Cubic Rot', sample_rate=RATE, bar_frames=BAR,
                   layers=layers, gains_linear=GAINS, mix_db=TRIMS)
    (GAME / 'Layers.json').write_text(json.dumps(catalog, indent=2) + '\n', encoding='utf8')
    return layers


def render_live(layers):
    """Keep the original Live set intact. Each scene launches all seven clips in Legato."""
    with gzip.open(PROJECT / '02 Cubic Rot.als', 'rb') as f:
        root = ET.parse(f)
    live = root.find('LiveSet')
    tracks = live.find('Tracks')
    next_id = int(live.find('NextPointeeId').get('Value'))
    for i in (5, 6):
        track = deepcopy(tracks[0])
        track.set('Id', str(20 + i))
        for el in track.iter():
            if (el.tag == 'Pointee' or el.tag.endswith('Target')) and 'Id' in el.attrib:
                el.set('Id', str(next_id))
                next_id += 1
        tracks.insert(i, track)

    def set_value(parent, key, value):
        parent.find(key).set('Value', str(value))

    set_value(live, 'NextPointeeId', next_id)
    set_value(live, 'Transport/LoopLength', 480 * 4)
    for scene, state in zip(live.find('Scenes'), STATES):
        set_value(scene, 'Annotation', f'Cubic Rot / {state} / 98 BPM')
    folder = PROJECT / 'Samples/Loops/Rot OST'
    folder.mkdir(exist_ok=True, parents=True)
    colors = [15, 17, 12, 8, 3, 5, 27]
    for i, layer in enumerate(layers):
        name, bars = NAMES[i], layer['bars']
        path = folder / (layer['clip'] + '.wav')
        shutil.copyfile(GAME / path.name, path)
        track = tracks[i]
        for tag in ('EffectiveName', 'UserName'):
            set_value(track, 'Name/' + tag, f'{i+1}  {name}')
        set_value(track, 'Name/Annotation', f'Cubic Rot / {bars} bars')
        set_value(track, 'Color', colors[i])
        clips = track.findall('.//AudioClip')
        assert len(clips) == 5
        for j, clip in enumerate(clips):
            # Arrangement plays the whole joint cycle at Pressure.
            scene = j if j < 4 else 2
            state = STATES[scene]
            gain = GAINS[state][i] * 10**(TRIMS[scene]/20)
            set_value(clip, 'Name', f'{name} / {state}' if gain else f'{name} / off')
            set_value(clip, 'Annotation', f'Cubic Rot / {bars} bars / {state}')
            set_value(clip, 'Color', colors[i] if gain else 69)
            set_value(clip, 'SampleVolume', f'{gain:.9f}')
            set_value(clip, 'CurrentEnd', 4 * (bars if j < 4 else 480))
            for tag in ('Loop/LoopEnd', 'Loop/OutMarker', 'Loop/HiddenLoopEnd',
                        'ScrollerTimePreserver/RightTime'):
                set_value(clip, tag, 4 * bars)
            set_value(clip, 'Loop/LoopOn', 'true')
            set_value(clip, 'IsWarped', 'true')
            sample = clip.find('SampleRef')
            set_value(sample, 'DefaultDuration', BAR * bars)
            set_value(sample, 'LastModDate', int(path.stat().st_mtime))
            set_value(sample, 'FileRef/RelativePath', path.relative_to(PROJECT).as_posix())
            set_value(sample, 'FileRef/Path', path)
            set_value(sample, 'FileRef/OriginalFileSize', path.stat().st_size)
            marker = clip.find('WarpMarkers')[1]
            marker.set('SecTime', f'{BAR * bars / RATE:.12f}')
            marker.set('BeatTime', str(4 * bars))
    with gzip.open(PROJECT / 'Cubic Rot - Dynamic OST.als', 'wb') as out:
        root.write(out, encoding='UTF-8', xml_declaration=True)


def demo(loops):
    # All stems run continuously. Their joint phase is never reset on a change.
    cues = [(0, 0), (4, 1), (8, 2), (12, 3), (16, 2), (18, 1), (20, 0),
            (24, 1), (26, 2), (28, 3), (32, 2), (33, 1), (34, 0)]
    n = BAR * 36
    mix = np.zeros((n, 2), np.float32)
    for k, x in enumerate(loops):
        vol = np.empty(n, np.float32)
        previous = 0
        for bar, state in cues:
            gain = GAINS[STATES[state]][k] * 10**(TRIMS[state] / 20)
            rise = state > previous
            end = bar * BAR
            start = end - round(RATE * (.12 if rise else .38))
            if end:
                t = np.linspace(0, 1, end-start, dtype=np.float32)
                vol[start:end] += (gain - vol[start-1]) * t*t*(3-2*t)
            vol[end:] = gain
            previous = state
        for i in range(0, n, len(x)):
            v = vol[i:i+len(x)]
            mix[i:i+len(v)] += x[:len(v)] * v[:, None]
    mix[:RATE//2] *= np.linspace(0, 1, RATE//2)[:, None]
    mix[-BAR:] *= np.linspace(1, 0, BAR)[:, None]
    return mix


if __name__ == '__main__':
    loops = arrange(read_source())
    render_live(render_game(loops))
    write_wav(PROJECT / 'Preview/Cubic Rot - Dynamic OST.wav', demo(loops))
