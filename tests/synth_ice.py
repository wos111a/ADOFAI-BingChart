"""Render the release instrument from oscillators only. Python 3, standard library."""
from math import exp, sin, pi, tanh
from pathlib import Path
from random import Random
import struct
import sys
import wave

def render():
    sr = 44100
    phase = 0.
    noise = Random(44100)
    frames = []
    for i in range(round(sr*.28)):
        t = i/sr
        # A short mallet impulse excites a pitched body and two brighter resonances.
        phase += 2*pi*(459 - 6*exp(-t/.012) + 1.7*sin(2*pi*23*t)*exp(-t/.085))/sr
        attack = (1-exp(-t/.0024))**2
        body = .88*exp(-t/.042) + .18*exp(-t/.155)
        core = body*(sin(phase)+.14*exp(-t/.035)*sin(3*phase+.38))
        upper = .26*(t/.042)*exp(1-t/.042)*sin(5*phase+.31)
        chime = .108*(t/.079)*exp(1-t/.079)*sin(6.013*phase+1.12)
        fleck = .086*exp(-t/.019)*sin(10.92*phase+.14)
        strike = .091*exp(-t/.007)*noise.uniform(-1,1)
        envelope = attack*min(1,(.28-t)/.04)**2
        frames.append(tanh(1.32*envelope*(core+upper+chime+fleck+strike)))
    gain = 30500/max(map(abs,frames))
    return sr, b"".join(struct.pack("<h", round(x*gain)) for x in frames)

if __name__=="__main__":
    if len(sys.argv)!=2:
        raise SystemExit("Usage: python tests/synth_ice.py output.wav")
    output = Path(sys.argv[1])
    output.parent.mkdir(parents=True,exist_ok=True)
    rate, pcm = render()
    with wave.open(str(output),"wb") as out:
        out.setparams((1,2,rate,0,"NONE",""))
        out.writeframes(pcm)
