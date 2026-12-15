import { useEffect, useRef, useState } from 'react';
import type { Room } from './api';
import { errorMessage } from './api';

const melodies = {
  enabled: [440, 660], question: [440], locked: [660],
  correct: [523, 659, 784], incorrect: [330, 220], warning: [880, 880],
  finished: [523, 659, 784, 1047],
};

export function useArenaAudio(room: Room, remaining: number) {
  const context = useRef<AudioContext | null>(null);
  const [enabled, setEnabled] = useState(false);
  const [error, setError] = useState('');
  const lastEvent = useRef('');
  const warnedRound = useRef(-1);

  function play(cue: keyof typeof melodies) {
    const audio = context.current;
    if (!audio || audio.state !== 'running') return;
    melodies[cue].forEach((frequency, index) => {
      const oscillator = audio.createOscillator();
      const gain = audio.createGain();
      const start = audio.currentTime + index * 0.15;
      oscillator.frequency.value = frequency;
      gain.gain.setValueAtTime(0, start);
      gain.gain.linearRampToValueAtTime(0.035, start + 0.01);
      gain.gain.exponentialRampToValueAtTime(0.001, start + 0.12);
      oscillator.connect(gain);
      gain.connect(audio.destination);
      oscillator.onended = () => { oscillator.disconnect(); gain.disconnect(); };
      oscillator.start(start);
      oscillator.stop(start + 0.13);
    });
  }

  async function toggle() {
    try {
      setError('');
      if (enabled) {
        await context.current?.suspend();
        setEnabled(false);
      } else {
        context.current ??= new AudioContext();
        await context.current.resume();
        if (context.current.state !== 'running') throw new Error('Audio is blocked by the browser. Try enabling sound again.');
        setEnabled(true);
        play('enabled');
      }
    } catch (e) { setError(`Sound unavailable: ${errorMessage(e)}`); }
  }

  useEffect(() => {
    const event = `${room.round}:${room.status}:${room.selectedOption === null ? 'open' : 'locked'}`;
    if (lastEvent.current !== event) {
      lastEvent.current = event;
      if (enabled) {
        if (room.status === 'Finished') play('finished');
        else if (room.status === 'Reveal') play(room.selectedOption === room.question?.correctIndex ? 'correct' : 'incorrect');
        else if (room.status === 'Question') play(room.selectedOption === null ? 'question' : 'locked');
      }
    }
    if (room.status === 'Question' && remaining > 0 && remaining <= 5 && warnedRound.current !== room.round) {
      warnedRound.current = room.round;
      if (enabled && room.selectedOption === null) play('warning');
    }
  }, [room.round, room.status, room.selectedOption, room.question?.correctIndex, remaining, enabled]);

  useEffect(() => () => {
    const audio = context.current;
    context.current = null;
    if (audio) void audio.close().catch(e => console.error('Could not close arena audio', e));
  }, []);

  return { enabled, error, toggle };
}
