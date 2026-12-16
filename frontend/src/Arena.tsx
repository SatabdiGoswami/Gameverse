import { useEffect, useRef, useState } from 'react';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { ArrowLeft, Check, Clock3, Copy, Crown, Medal, Play, Swords, Trophy, Users, Wifi, WifiOff } from 'lucide-react';
import { api, errorMessage } from './api';
import type { Hint, Room, Session } from './api';
import { useArenaAudio } from './useArenaAudio';

export function Arena({ initial, session, exit }: { initial: Room; session: Session; exit: () => void }) {
  const [room, setRoom] = useState(initial);
  const [error, setError] = useState('');
  const [connected, setConnected] = useState(false);
  const [busy, setBusy] = useState(false);
  const [copied, setCopied] = useState(false);
  const [hint, setHint] = useState<Hint | null>(null);
  const [hintBusy, setHintBusy] = useState(false);
  const [hintError, setHintError] = useState<{ round: number; text: string } | null>(null);
  const [hintMode, setHintMode] = useState('success');
  const [demoModes, setDemoModes] = useState(false);
  const [now, setNow] = useState(() => Date.now());
  const [offset, setOffset] = useState(() => Date.parse(initial.serverTime) - now);
  const lastServerTime = useRef(Date.parse(initial.serverTime));

  useEffect(() => {
    let active = true;
    void api<{ demoModes: boolean }>('/rooms/hint-capabilities', session.token)
      .then(result => { if (active) setDemoModes(result.demoModes); })
      .catch(e => { if (active) setError(errorMessage(e)); });
    return () => { active = false; };
  }, [session.token]);

  function accept(next: Room) {
    if (Date.parse(next.serverTime) < lastServerTime.current) return;
    lastServerTime.current = Date.parse(next.serverTime);
    setOffset(Date.parse(next.serverTime) - Date.now());
    setRoom(next);
  }

  useEffect(() => {
    let active = true;
    let inFlight = false;
    const refresh = async () => {
      if (inFlight) return;
      inFlight = true;
      try {
        const next = await api<Room>(`/rooms/${initial.code}`, session.token);
        if (active) accept(next);
      } catch (e) { if (active) setError(errorMessage(e)); }
      finally { inFlight = false; }
    };
    const connection = new HubConnectionBuilder().withUrl('/hubs/game', { accessTokenFactory: () => session.token })
      .withAutomaticReconnect().configureLogging(LogLevel.Warning).build();
    connection.on('RoomUpdated', () => void refresh());
    connection.onreconnecting(() => { if (active) setConnected(false); });
    connection.onclose(() => { if (active) setConnected(false); });
    const watch = async () => {
      await connection.invoke('WatchRoom', initial.code);
      if (active) { setConnected(true); await refresh(); }
    };
    connection.onreconnected(() => { void watch().catch(e => { if (active) setError(errorMessage(e)); }); });
    void connection.start().then(watch).catch(e => { if (active) { console.warn('SignalR unavailable; polling remains active.', e); setConnected(false); } });
    const poll = window.setInterval(() => void refresh(), 2000);
    const tick = window.setInterval(() => setNow(Date.now()), 100);
    void refresh();
    return () => { active = false; clearInterval(poll); clearInterval(tick); void connection.stop().catch(console.error); };
  }, [initial.code, session.token]);

  async function action(path: string, body?: unknown) {
    setBusy(true); setError('');
    try {
      if (path === 'leave') { await api<void>(`/rooms/${room.code}/leave`, session.token, 'POST'); exit(); }
      else accept(await api<Room>(`/rooms/${room.code}/${path}`, session.token, 'POST', body));
    } catch (e) { setError(errorMessage(e)); }
    finally { setBusy(false); }
  }

  const remaining = room.deadline ? Math.max(0, Math.ceil((Date.parse(room.deadline) - now - offset) / 1000)) : 0;
  const audio = useArenaAudio(room, remaining);
  const winners = room.players.filter(x => x.score === room.players[0]?.score);
  const me = room.players.find(x => x.userId === session.user.id);
  const answered = room.selectedOption !== null;
  const currentHint = room.status === 'Question' && remaining > 0 && hint?.round === room.round ? hint : null;
  async function requestHint() {
    setHintBusy(true); setHintError(null);
    const signal = AbortSignal.timeout(5000);
    try {
      setHint(await api<Hint>(`/rooms/${room.code}/hint`, session.token, 'POST', { round: room.round, mode: hintMode }, signal));
    } catch (e) {
      setHintError({ round: room.round, text: signal.aborted
        ? 'Hint request timed out. Try again while the question is open.'
        : errorMessage(e) });
    }
    finally { setHintBusy(false); }
  }

  return <div className="arena-page">
    <div className="arena-tools"><button className="text-button" aria-pressed={audio.enabled} onClick={() => void audio.toggle()}>{audio.enabled ? 'Mute sound' : 'Enable sound'}</button><small>Original synthesized game cues. Sound starts off.</small></div>
    {audio.error && <div className="error-banner" role="alert">{audio.error}</div>}
    <div className="arena-topline"><button className="text-button" onClick={exit}><ArrowLeft size={16} /> Back to arena</button><span className={`connection-pill ${connected ? '' : 'offline'}`}>{connected ? <Wifi size={14} /> : <WifiOff size={14} />}{connected ? 'Live connection' : 'Polling every 2s - reconnecting'}</span></div>
    {error && <div className="error-banner" role="alert">{error}<button onClick={() => setError('')}>Dismiss</button></div>}
    <div className="arena-layout"><section className="panel game-panel">
      {room.status === 'Lobby' && <div className="lobby-content"><div className="lobby-emblem"><Swords size={42} /></div><div className="eyebrow">THE CALM BEFORE THE COMPETITION</div><h1>Your battle starts here.</h1><p>Share this code. Gather your squad. Let the best mind win.</p><div className="room-code-display"><small>ROOM CODE</small><strong>{room.code}</strong><button className="text-button" onClick={() => { void navigator.clipboard.writeText(room.code).then(() => { setCopied(true); window.setTimeout(() => setCopied(false), 2000); }).catch(e => setError(errorMessage(e))); }}>{copied ? <Check size={15} /> : <Copy size={15} />}{copied ? 'Copied!' : 'Copy code'}</button></div><div className="lobby-settings"><span>{room.categoryName}</span><span>{room.totalRounds} rounds</span><span>{room.secondsPerQuestion}s per question</span></div>
        {room.hostId === session.user.id ? <button className="button primary" disabled={busy} onClick={() => void action('start')}><Play size={18} />{room.players.length === 1 ? 'Start solo practice' : 'Start battle'}</button> : <div className="waiting-message"><span className="status-dot" /> Waiting for the host to start...</div>}<button className="text-button leave-button" disabled={busy} onClick={() => void action('leave')}>Leave lobby</button></div>}
      {(room.status === 'Question' || room.status === 'Reveal') && room.question && <>
        <div className="question-topline"><span className="hero-badge">ROUND {room.round + 1} / {room.totalRounds}</span><span className="subtle-tag">{room.question.difficulty}</span><span className={`timer ${remaining <= 5 ? 'urgent' : ''}`}><Clock3 size={19} />{remaining}s</span></div>
        <div className="timer-track"><div style={{ width: `${Math.min(100, remaining / (room.status === 'Reveal' ? 4 : room.secondsPerQuestion) * 100)}%` }} /></div>
        <p className="question-category">{room.categoryName}</p><h2 className="question-text">{room.question.text}</h2>
        {room.status === 'Question' && <div className="hint-panel">
          <div className="arena-tools"><button className="button secondary small-button" disabled={hintBusy || answered || remaining <= 0} onClick={() => void requestHint()}>{hintBusy ? 'Getting hint...' : 'Get hint'}</button>
            {demoModes && <label>Hint demonstration <select aria-label="Hint demonstration" value={hintMode} onChange={e => setHintMode(e.target.value)} disabled={hintBusy}>
              <option value="success">Success</option><option value="validation">Invalid provider output</option><option value="timeout">Provider timeout</option>
            </select></label>}</div>
          <small>Get a question-specific clue without revealing the answer. The timer keeps running.</small>
          {hintBusy && <p role="status">Getting a hint for this question...</p>}
          {hintError?.round === room.round && !answered && <div className="error-banner" role="alert">{hintError.text}</div>}
          {currentHint && !answered && <div role="status" className="hint-result">
            <strong>{currentHint.text}</strong><p>{currentHint.fallback ? `${currentHint.mode === 'timeout' ? 'Provider timed out' : 'Provider output rejected'} - using a validated local fallback.` : 'One wrong answer has been ruled out. Choose from the remaining three.'}</p><small>Request ID: {currentHint.requestId}</small>
          </div>}
        </div>}
        <div className="answer-grid">{room.question.options.map((option, i) => <button key={i} className={`answer-option ${currentHint?.excludedOption === i ? 'excluded' : ''} ${room.selectedOption === i ? 'chosen' : ''} ${room.question?.correctIndex === i ? 'correct' : ''} ${room.status === 'Reveal' && room.selectedOption === i && room.question?.correctIndex !== i ? 'incorrect' : ''}`} disabled={busy || answered || room.status !== 'Question' || remaining <= 0 || currentHint?.excludedOption === i} onClick={() => void action('answer', { round: room.round, optionIndex: i })}><span className="answer-letter">{'ABCD'[i]}</span><span className="answer-text">{option}{currentHint?.excludedOption === i && <small className="hint-exclusion">Ruled out by hint</small>}</span>{room.question?.correctIndex === i && <Check size={19} />}</button>)}</div>
        <div className="answer-status" role="status">{room.status === 'Reveal' ? <><strong>{answered ? room.selectedOption === room.question.correctIndex ? 'Nailed it!' : 'A new fact for your next battle.' : "Time's up!"}</strong><p>{room.question.explanation}</p><small>{room.round + 1 === room.totalRounds ? 'Results' : 'Next question'} in {remaining}s</small></> : answered ? <><Check size={21} /><strong>Answer locked in.</strong><p>Keep your eyes on the leaderboard. Results are coming.</p></> : remaining === 0 ? 'Waiting for the server to reveal the answer...' : <p>Choose wisely. Answer quickly. You can only submit once.</p>}</div>
      </>}
      {room.status === 'Finished' && <div className="results-content"><div className="winner-emblem"><Trophy size={65} /></div><div className="eyebrow">BATTLE COMPLETE</div><h1>{room.players.length === 1 ? 'Practice makes progress.' : winners.some(x => x.userId === session.user.id) ? 'The arena is yours!' : 'What a battle.'}</h1><p>{room.players.length === 1 ? 'Your solo run is in the books.' : `${winners.map(x => x.username).join(' & ')} ${winners.length > 1 ? 'share the crown' : 'takes the crown'}.`}</p><div className="final-score"><span>YOUR FINAL SCORE</span><strong>{me?.score.toLocaleString()}</strong><span>POINTS</span></div><p>{room.totalRounds} rounds <span className="separator">/</span> {room.players.length} players <span className="separator">/</span> {room.categoryName}</p><button className="button primary" onClick={exit}>Back to the arena <Swords size={18} /></button></div>}
    </section><aside className="panel live-scoreboard"><div className="panel-title"><h3>{room.status === 'Lobby' ? <Users size={18} /> : <Medal size={18} />}{room.status === 'Lobby' ? 'Your squad' : 'Live standings'}</h3><span className="count-pill">{room.players.length}/12</span></div>
      {room.players.map((player, i) => <div className={`scoreboard-row ${player.userId === session.user.id ? 'self' : ''}`} key={player.userId}><span className="rank">{room.status === 'Lobby' ? <span className="status-dot" /> : i + 1}</span><span className={`avatar avatar-${i % 4}`}>{player.username.slice(0, 2).toUpperCase()}</span><div className="leader-name"><strong>{player.username}{player.userId === room.hostId && <Crown size={12} />}</strong><small>{player.userId === session.user.id ? 'You' : 'Player'}{player.hasAnswered && room.status === 'Question' ? ' / Answer locked' : ''}</small></div><strong>{player.score.toLocaleString()}</strong></div>)}
      <div className="scoreboard-note"><ShieldNote />{room.status === 'Lobby' ? 'Players listed are room members, not an online presence indicator.' : 'Scores update after the round ends. Fast + correct = more points.'}</div>
    </aside></div>
  </div>;
}

function ShieldNote() { return <span className="status-dot" />; }
