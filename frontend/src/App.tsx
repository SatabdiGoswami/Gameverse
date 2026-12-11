import { useEffect, useRef, useState } from 'react';
import type { FormEvent, ReactNode } from 'react';
import { ArrowRight, Atom, Check, ChevronRight, Code2, Gamepad2, Globe2, History, LayoutDashboard, LogOut, Plus, Search, Shield, Sparkles, Swords, Target, Trophy, Users, X, Zap } from 'lucide-react';
import { api, errorMessage, readSession } from './api';
import type { Category, HistoryItem, Leader, Room, Session, Stats } from './api';
import { Arena } from './Arena';
import { Admin } from './Admin';

type Page = 'arena' | 'leaderboard' | 'history' | 'admin';
type Modal = 'login' | 'register' | 'create' | 'join' | 'guide' | null;
const categoryIcons = [Atom, Code2, Globe2, Sparkles];

function Dialog({ title, close, children }: { title: string; close: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => { ref.current?.showModal(); }, []);
  return <dialog ref={ref} onCancel={close} aria-labelledby="dialog-title">
    <div className="dialog-heading"><h2 id="dialog-title">{title}</h2><button className="icon-button" onClick={close} aria-label="Close dialog"><X size={20} /></button></div>
    {children}
  </dialog>;
}

function App() {
  const [session, setSession] = useState<Session | null>(readSession);
  const [page, setPage] = useState<Page>('arena');
  const [modal, setModal] = useState<Modal>(null);
  const [afterAuth, setAfterAuth] = useState<Modal>(null);
  const [categoryId, setCategoryId] = useState('');
  const [categories, setCategories] = useState<Category[]>([]);
  const [stats, setStats] = useState<Stats | null>(null);
  const [leaders, setLeaders] = useState<Leader[]>([]);
  const [history, setHistory] = useState<HistoryItem[]>([]);
  const [period, setPeriod] = useState('all');
  const [query, setQuery] = useState('');
  const [room, setRoom] = useState<Room | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [formError, setFormError] = useState('');
  const [revision, setRevision] = useState(0);

  useEffect(() => {
    let active = true;
    Promise.all([api<Category[]>('/categories'), api<Stats>('/stats'), api<Leader[]>(`/leaderboard?period=${period}`),
      session ? api<HistoryItem[]>('/history', session.token) : Promise.resolve([])])
      .then(([c, s, l, h]) => { if (active) { setCategories(c); setStats(s); setLeaders(l); setHistory(h); setError(''); } })
      .catch(e => { if (active) setError(errorMessage(e)); })
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [session, revision, period]);

  useEffect(() => {
    if (!session) return;
    const timeout = window.setTimeout(() => {
      sessionStorage.removeItem('gameverse-session');
      setSession(null); setRoom(null); setModal('login');
      setFormError('Your session expired. Sign in to continue.');
    }, Math.max(0, Date.parse(session.expiresAt) - Date.now()));
    return () => clearTimeout(timeout);
  }, [session]);

  function open(next: Modal) {
    setFormError('');
    if (!session && (next === 'create' || next === 'join')) { setAfterAuth(next); setModal('register'); }
    else setModal(next);
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setBusy(true); setFormError('');
    const values = new FormData(event.currentTarget);
    try {
      if (modal === 'login' || modal === 'register') {
        const result = await api<Session>(`/auth/${modal}`, undefined, 'POST', Object.fromEntries(values));
        sessionStorage.setItem('gameverse-session', JSON.stringify(result));
        setSession(result); setModal(afterAuth); setAfterAuth(null);
      } else if (session && modal === 'create') {
        const result = await api<Room>('/rooms/', session.token, 'POST', {
          categoryId: categoryId ? Number(categoryId) : null,
          questionCount: Number(values.get('questionCount')),
          secondsPerQuestion: Number(values.get('secondsPerQuestion')),
          difficulty: values.get('difficulty') || null,
        });
        setRoom(result); setModal(null);
      } else if (session && modal === 'join') {
        const code = String(values.get('code')).trim().toUpperCase();
        setRoom(await api<Room>(`/rooms/${encodeURIComponent(code)}/join`, session.token, 'POST'));
        setModal(null);
      }
    } catch (e) { setFormError(errorMessage(e)); }
    finally { setBusy(false); }
  }

  async function resume(code: string) {
    if (!session) return;
    setBusy(true);
    try { setRoom(await api<Room>(`/rooms/${code}`, session.token)); }
    catch (e) { setError(errorMessage(e)); }
    finally { setBusy(false); }
  }

  const navigate = (next: Page) => { setPage(next); setRoom(null); setRevision(x => x + 1); };
  const finished = history.filter(x => x.status === 'Finished');
  const totalScore = finished.reduce((sum, x) => sum + x.score, 0);
  const myRank = leaders.findIndex(x => x.userId === session?.user.id);
  const filtered = categories.filter(x => `${x.name} ${x.description}`.toLowerCase().includes(query.toLowerCase()));

  return <div className="app-shell">
    <aside className="sidebar">
      <button className="brand" onClick={() => navigate('arena')} aria-label="GameVerse home"><span className="brand-icon"><Gamepad2 /></span><span>Game<span className="text-purple-400">Verse</span><small>THE TRIVIA BATTLE ARENA</small></span></button>
      <div className="nav-label">PLAY. THINK. CONQUER.</div>
      <nav aria-label="Main navigation">
        {([{ id: 'arena', label: 'Battle arena', icon: LayoutDashboard }, { id: 'leaderboard', label: 'Leaderboard', icon: Trophy }, { id: 'history', label: 'My game history', icon: History },
          ...(session?.user.role === 'Admin' ? [{ id: 'admin', label: 'Admin studio', icon: Shield }] : [])] as const).map(item =>
          <button key={item.id} aria-label={item.label} className={`nav-item ${page === item.id ? 'active' : ''}`} onClick={() => navigate(item.id as Page)}>
            <item.icon size={19} /><span>{item.label}</span>{page === item.id && <span className="nav-dot" />}
          </button>)}
      </nav>
      <div className="sidebar-card"><span className="mini-icon"><Zap size={22} /></span><h3>Great minds. Epic battles.</h3><p>Your next friendly rivalry is one room code away.</p><button onClick={() => open('create')}>Start a battle <ArrowRight size={15} /></button></div>
      <div className="sidebar-bottom"><span className="status-dot" /> REAL-TIME MULTIPLAYER <span className="version">v1.0</span></div>
    </aside>
    <div className="main-shell">
      <header className="topbar">
        <div className="breadcrumb">GameVerse <ChevronRight size={14} /><strong>{room ? 'Live battle' : page === 'arena' ? 'Battle arena' : page === 'history' ? 'Game history' : page === 'admin' ? 'Admin studio' : 'Leaderboard'}</strong></div>
        <div className="topbar-actions"><span className="live-pill"><span className="status-dot" /> LET'S PLAY</span>
          {session ? <><span className="avatar small">{session.user.username.slice(0, 2).toUpperCase()}</span><span className="username">{session.user.username}</span><button className="icon-button" aria-label="Sign out" onClick={() => { sessionStorage.removeItem('gameverse-session'); setSession(null); setRoom(null); setPage('arena'); }}><LogOut size={18} /></button></>
            : <button className="button small-button secondary" onClick={() => { setAfterAuth(null); open('login'); }}>Sign in <ArrowRight size={15} /></button>}
        </div>
      </header>
      <main>
        {error && <div className="error-banner" role="alert">{error}<button onClick={() => setRevision(x => x + 1)}>Retry</button></div>}
        {room && session ? <Arena key={room.code} initial={room} session={session} exit={() => { setRoom(null); setRevision(x => x + 1); }} /> : <>
          <div className="page-heading"><div><div className="eyebrow"><span className="purple-line" /> YOUR NEXT CHALLENGE STARTS HERE</div>
            <h1>{page === 'arena' ? <>Ready to <span>outsmart</span> the competition?</> : page === 'leaderboard' ? <>The <span>leaderboard.</span></> : page === 'history' ? <>Your arena <span>journey.</span></> : <>Behind the <span>battle.</span></>}</h1>
            <p>{page === 'arena' ? `Welcome${session ? ` back, ${session.user.username}` : ' to GameVerse'}. Bring your knowledge. Find your rivals. Make every second count.` : page === 'leaderboard' ? 'Big brains. Fast answers. See who is leading the universe.' : page === 'history' ? 'Every game is a new story. Pick up where you left off.' : 'Create questions, curate categories and keep your arena in shape.'}</p></div>
          </div>
          {page === 'arena' && <>
            <section className="hero-panel">
              <div className="hero-copy"><div className="hero-badge"><Swords size={14} /> MULTIPLAYER TRIVIA. REIMAGINED.</div><h2>Small questions.<br /><span>Legendary battles.</span></h2><p>Challenge your friends in a real-time showdown.<br className="desktop-break" /> Think fast, climb the ranks, and own the arena.</p>
                <div className="hero-actions"><button className="button primary" onClick={() => { setCategoryId(''); open('create'); }}><Plus size={18} /> Create a room <ArrowRight size={17} /></button><button className="button hero-secondary" onClick={() => open('join')}><Users size={18} /> Join a room</button></div>
                <div className="hero-footnotes"><span><Check size={13} /> Up to 12 players</span><span><Check size={13} /> Live leaderboards</span><span><Check size={13} /> Free to play</span></div>
              </div>
              <div className="hero-art" aria-hidden="true"><div className="orbit orbit-one" /><div className="orbit orbit-two" /><div className="art-star star-one">+</div><div className="art-star star-two">+</div><div className="floating-tile tile-brain"><Atom size={30} /></div><div className="trophy-platform" /><div className="trophy-orb"><Trophy size={110} strokeWidth={1.4} /></div><div className="floating-tile tile-bolt"><Zap size={29} /></div><div className="art-caption"><span className="status-dot" /> THE ARENA IS YOURS</div></div>
            </section>
            <section className="stats-grid" aria-label="Arena statistics">
              {[{ icon: Users, label: 'Registered players', value: stats?.players, color: 'purple' }, { icon: Swords, label: 'Battles completed', value: stats?.gamesPlayed, color: 'blue' }, { icon: Target, label: 'Questions to conquer', value: stats?.questions, color: 'orange' }, { icon: Zap, label: 'Battles in progress', value: stats?.activeRooms, color: 'green' }].map(s =>
                <div className="stat-card" key={s.label}><span className={`stat-icon ${s.color}`}><s.icon size={21} /></span><div><strong>{s.value === undefined ? '--' : s.value.toLocaleString()}</strong><span>{s.label}</span></div></div>)}
            </section>
            <div className="dashboard-grid">
              <div>
                <div className="section-heading"><div><h2>Choose your battlefield <span className="count-pill">{categories.length}</span></h2><p>Find your forte. Or step outside your comfort zone.</p></div></div>
                <div className="category-toolbar"><span className="filter-chip"><Sparkles size={14} /> All categories</span><label className="search-box"><Search size={16} /><input aria-label="Search categories" placeholder="Find a category..." value={query} onChange={e => setQuery(e.target.value)} /></label></div>
                <div className="category-grid">
                  {filtered.map((category, i) => { const Icon = categoryIcons[i % categoryIcons.length]; return <button className={`category-card category-${i % 4}`} key={category.id} onClick={() => { setCategoryId(String(category.id)); open('create'); }}>
                    <div className="category-card-top"><span className="category-icon"><Icon size={28} /></span><span className="category-arrow"><ArrowRight size={18} /></span></div>
                    <h3>{category.name}</h3><p>{category.description}</p><div className="category-footer"><span>{category.questionCount} questions</span><span>ENTER ARENA <ChevronRight size={12} /></span></div>
                  </button>; })}
                </div>
                {!filtered.length && <div className="empty-state"><Search /><h3>{loading ? 'Loading your battlefields...' : categories.length ? 'No matching categories' : 'Your question bank is waiting'}</h3><p>{categories.length ? 'Try a different search.' : 'Import the demo bank or add questions in the admin studio.'}</p></div>}
                <div className="how-it-works"><span className="how-icon"><Gamepad2 size={24} /></span><div><h3>New to the arena?</h3><p>Three steps. One winner. A whole lot of fun.</p></div><button onClick={() => open('guide')}>How to play <ArrowRight size={15} /></button></div>
              </div>
              <aside className="dashboard-aside">
                <section className="panel leaderboard-preview"><div className="panel-title"><h3><Trophy size={18} className="text-amber-400" /> Arena champions</h3><span className="subtle-tag">ALL TIME</span></div>
                  <p className="panel-subtitle">A little inspiration for your next battle.</p>
                  {leaders.slice(0, 4).map((leader, i) => <div className="leader-row" key={leader.userId}><span className={`rank rank-${i}`}>{i === 0 ? <Trophy size={15} /> : `0${i + 1}`}</span><span className={`avatar avatar-${i % 4}`}>{leader.username.slice(0, 2).toUpperCase()}</span><div className="leader-name"><strong>{leader.username}</strong><small>{leader.wins} {leader.wins === 1 ? 'win' : 'wins'}</small></div><strong className="points">{leader.totalPoints.toLocaleString()}<small>PTS</small></strong></div>)}
                  {!leaders.length && <div className="empty-champions"><Trophy size={34} /><strong>The top spot is open.</strong><p>Finish a battle to make your mark.</p></div>}
                  <button className="panel-link" onClick={() => navigate('leaderboard')}>View full leaderboard <ArrowRight size={15} /></button>
                </section>
                <section className="personal-card"><div className="panel-title"><h3><Zap size={18} /> Your player snapshot</h3></div><p>{session ? 'Every round brings you closer to the top.' : 'Your next great streak starts with a hello.'}</p>
                  <div className="personal-stats"><div><strong>{session ? totalScore.toLocaleString() : '--'}</strong><span>POINTS*</span></div><div><strong>{session ? finished.length : '--'}</strong><span>BATTLES*</span></div><div><strong>{myRank >= 0 ? `#${myRank + 1}` : '--'}</strong><span>RANK</span></div></div>
                  <button onClick={() => session ? navigate('history') : open('register')}>{session ? 'See your game history' : 'Create your player profile'} <ArrowRight size={15} /></button>{session && <small className="snapshot-note">*From your latest 50 rooms.</small>}
                </section>
              </aside>
            </div>
          </>}
          {page === 'leaderboard' && <section className="panel wide-panel"><div className="section-heading"><h2><Trophy size={23} /> Top players</h2><div className="segmented"><button className={period === 'all' ? 'selected' : ''} onClick={() => setPeriod('all')}>All time</button><button className={period === 'week' ? 'selected' : ''} onClick={() => setPeriod('week')}>Last 7 days</button></div></div>
            <div className="table-scroll"><table><thead><tr><th>Rank</th><th>Player</th><th>Games</th><th>Wins</th><th>Total points</th></tr></thead><tbody>{leaders.map((p, i) => <tr key={p.userId} className={p.userId === session?.user.id ? 'my-row' : ''}><td>#{i + 1}</td><td><span className="table-player"><span className="avatar small">{p.username.slice(0, 2).toUpperCase()}</span>{p.username}{p.userId === session?.user.id && <small>YOU</small>}</span></td><td>{p.gamesPlayed}</td><td>{p.wins}</td><td className="score-text">{p.totalPoints.toLocaleString()}</td></tr>)}</tbody></table></div>
            {!leaders.length && <div className="empty-state"><Trophy /><h3>No champions yet</h3><p>Play a full battle to earn your place on the board.</p><button className="button primary" onClick={() => open('create')}>Start a battle</button></div>}
            <p className="table-note">Top 100 players, ranked by total points. Tied winners all receive a win. Solo games count.</p>
          </section>}
          {page === 'history' && <section className="panel wide-panel"><h2><History size={23} /> Recent rooms</h2>{!session ? <div className="empty-state"><Shield /><h3>Your journey is yours.</h3><p>Sign in to see your scores and rejoin your games.</p><button className="button primary" onClick={() => open('login')}>Sign in</button></div> : !history.length ? <div className="empty-state"><Gamepad2 /><h3>Your first battle is calling.</h3><p>Create a room, invite a friend, and make some history.</p><button className="button primary" onClick={() => open('create')}>Create a room</button></div> :
            <div className="history-list">{history.map(game => <div className="history-row" key={game.code}><span className={`stat-icon ${game.won ? 'orange' : 'purple'}`}>{game.won ? <Trophy /> : <Swords />}</span><div><h3>{game.categoryName}</h3><p>{new Date(game.createdAt).toLocaleDateString()} <span className="separator">/</span> {game.players} players <span className="separator">/</span> {game.code}</p></div><span className={`status-tag ${game.status === 'Finished' ? 'finished' : ''}`}>{game.won ? 'Winner' : game.status}</span><strong>{game.score.toLocaleString()} <small>pts</small></strong><button className="button secondary small-button" disabled={busy} onClick={() => void resume(game.code)}>{game.status === 'Finished' ? 'Results' : 'Rejoin'}<ArrowRight size={14} /></button></div>)}</div>}<p className="table-note">Your latest 50 rooms. Waiting lobbies can be left from inside the room.</p></section>}
          {page === 'admin' && session?.user.role === 'Admin' && <Admin session={session} categories={categories} refreshCategories={() => setRevision(x => x + 1)} />}
        </>}
        <footer><span><Gamepad2 size={15} /> GameVerse <span className="footer-divider">/</span> A little knowledge. A lot of possibility.</span><button onClick={() => open('guide')}>Made for curious minds <Sparkles size={13} /></button></footer>
      </main>
    </div>
    {modal && <Dialog title={modal === 'register' ? 'Join the universe.' : modal === 'login' ? 'Welcome back, player.' : modal === 'create' ? 'Set the stage.' : modal === 'join' ? 'Your squad is waiting.' : 'Your guide to the arena'} close={() => { if (!busy) { setModal(null); setAfterAuth(null); } }}>
      {modal === 'guide' ? <div className="guide"><p>Knowledge is your superpower. Speed is your advantage.</p>{[['Create or join', 'Choose a category and share your six-character room code with friends. Start alone for solo practice, or invite up to 11 rivals.'], ['Lock it in', 'Everyone gets the same question. Choose one answer before the server timer runs out. Once submitted, your choice is final.'], ['Own the arena', 'Correct answers earn 500-1,000 points depending on speed. Wrong or late answers earn zero. Scores and explanations appear after each round.']].map(([title, detail], i) => <div key={title}><span>{i + 1}</span><section><h3>{title}</h3><p>{detail}</p></section></div>)}<p>Disconnected? Rejoin from your game history. The game keeps moving, so missed rounds earn no points.</p><button className="button primary full-width" onClick={() => open('create')}>Let's play <ArrowRight size={16} /></button></div> :
        <form onSubmit={submit} className="dialog-form">
          <p>{modal === 'register' ? 'Create your account. Your first victory starts here.' : modal === 'login' ? 'Sign in to pick up where you left off.' : modal === 'join' ? 'Enter the six-character code shared by your host.' : 'Invite your friends or start solo to sharpen your skills.'}</p>
          {formError && <div className="error-banner" role="alert">{formError}</div>}
          {(modal === 'register' || modal === 'login') && <>{modal === 'register' && <label>Player name<input name="username" placeholder="Your arena alias" autoComplete="username" pattern="[a-zA-Z0-9_]{3,24}" minLength={3} maxLength={24} required /><small>3-24 letters, numbers or underscores</small></label>}<label>Email address<input name="email" type="email" autoComplete="email" placeholder="you@example.com" required maxLength={254} /></label><label>Password<input name="password" type="password" autoComplete={modal === 'login' ? 'current-password' : 'new-password'} placeholder="At least 10 characters" minLength={modal === 'register' ? 10 : 1} maxLength={128} required /></label></>}
          {modal === 'join' && <label>Room code<input className="room-code-input" name="code" placeholder="ABC123" pattern="[A-Za-z0-9]{6}" maxLength={6} minLength={6} required autoComplete="off" /></label>}
          {modal === 'create' && <><label>Category<select aria-label="Category" value={categoryId} onChange={e => setCategoryId(e.target.value)}><option value="">Mixed universe - all categories</option>{categories.map(c => <option key={c.id} value={c.id}>{c.name} ({c.questionCount})</option>)}</select></label><div className="form-columns"><label>Questions<select aria-label="Questions" name="questionCount" defaultValue="5"><option value="3">3 rounds</option><option value="5">5 rounds</option><option value="10">10 rounds</option></select></label><label>Time per question<select aria-label="Time per question" name="secondsPerQuestion" defaultValue="20"><option value="15">15 seconds</option><option value="20">20 seconds</option></select></label></div><label>Difficulty<select aria-label="Difficulty" name="difficulty"><option value="">A bit of everything</option><option>Easy</option><option>Medium</option><option>Hard</option></select></label><div className="info-box"><Users size={18} /> Your room supports up to 12 players. Only you can start the game.</div></>}
          <button className="button primary full-width" disabled={busy}>{busy ? 'One moment...' : modal === 'register' ? 'Create account' : modal === 'login' ? 'Sign in' : modal === 'create' ? 'Create room' : 'Join room'}{!busy && <ArrowRight size={17} />}</button>
          {(modal === 'register' || modal === 'login') && <p className="auth-switch">{modal === 'register' ? 'Already part of the universe?' : 'New around here?'} <button type="button" onClick={() => { setFormError(''); setModal(modal === 'register' ? 'login' : 'register'); }}>{modal === 'register' ? 'Sign in' : 'Create an account'}</button></p>}
        </form>}
    </Dialog>}
  </div>;
}

export default App;
