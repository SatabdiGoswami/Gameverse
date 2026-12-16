import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { Check, Edit3, Plus, Trash2 } from 'lucide-react';
import { api, errorMessage } from './api';
import type { AdminQuestion, Category, Session, User } from './api';

const blankQuestion = { id: 0, categoryId: 0, text: '', options: ['', '', '', ''], correctIndex: 0, difficulty: 'Easy', explanation: '', hint: '' };

export function Admin({ session, categories, refreshCategories }: { session: Session; categories: Category[]; refreshCategories: () => void }) {
  const [tab, setTab] = useState('questions');
  const [questions, setQuestions] = useState<AdminQuestion[]>([]);
  const [users, setUsers] = useState<User[]>([]);
  const [stats, setStats] = useState<Record<string, number>>({});
  const [draft, setDraft] = useState<AdminQuestion>({ ...blankQuestion });
  const [categoryDraft, setCategoryDraft] = useState({ id: 0, name: '', description: '' });
  const [revision, setRevision] = useState(0);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    let active = true;
    Promise.all([api<AdminQuestion[]>('/admin/questions', session.token), api<User[]>('/admin/users', session.token), api<Record<string, number>>('/admin/stats', session.token)])
      .then(([q, u, s]) => { if (active) { setQuestions(q); setUsers(u); setStats(s); } })
      .catch(e => { if (active) setError(errorMessage(e)); });
    return () => { active = false; };
  }, [session.token, revision]);

  async function save(event: FormEvent) {
    event.preventDefault(); setBusy(true); setError(''); setNotice('');
    try {
      if (tab === 'questions') {
        await api(`/admin/questions${draft.id ? `/${draft.id}` : ''}`, session.token, draft.id ? 'PUT' : 'POST', draft);
        setDraft({ ...blankQuestion, options: ['', '', '', ''] });
      } else {
        await api(`/admin/categories${categoryDraft.id ? `/${categoryDraft.id}` : ''}`, session.token, categoryDraft.id ? 'PUT' : 'POST', categoryDraft);
        setCategoryDraft({ id: 0, name: '', description: '' });
      }
      setNotice('Saved. New content will be used in newly created rooms.');
      setRevision(x => x + 1); refreshCategories();
    } catch (e) { setError(errorMessage(e)); }
    finally { setBusy(false); }
  }
  async function remove(kind: string, id: number) {
    if (!window.confirm(`Delete this ${kind === 'questions' ? 'question' : 'category'}? This cannot be undone.`)) return;
    setBusy(true); setError(''); setNotice('');
    try {
      await api(`/admin/${kind}/${id}`, session.token, 'DELETE');
      setRevision(x => x + 1); refreshCategories();
      setNotice('Deleted. Existing games keep their original question snapshots.');
    } catch (e) { setError(errorMessage(e)); }
    finally { setBusy(false); }
  }
  return <div className="admin-page">
    <div className="stats-grid admin-stats">{Object.entries(stats).map(([key, value]) => <div className="stat-card" key={key}><div><strong>{value}</strong><span>{key.replace(/([A-Z])/g, ' $1')}</span></div></div>)}</div>
    <div className="segmented admin-tabs">{['questions', 'categories', 'users'].map(t => <button className={tab === t ? 'selected' : ''} onClick={() => { setTab(t); setNotice(''); }} key={t}>{t}</button>)}</div>
    {error && <div className="error-banner" role="alert">{error}<button onClick={() => { setError(''); setRevision(x => x + 1); }}>Retry</button></div>}
    {notice && <div className="success-banner" role="status"><Check size={17} />{notice}</div>}
    {tab === 'questions' && <div className="admin-grid">
      <form className="panel dialog-form admin-editor" onSubmit={save}><h2>{draft.id ? 'Edit question' : 'Add a question'}</h2><label>Category<select aria-label="Category" required value={draft.categoryId || ''} onChange={e => setDraft({ ...draft, categoryId: Number(e.target.value) })}><option value="" disabled>Select a category</option>{categories.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}</select></label><label>Question<textarea required maxLength={500} value={draft.text} onChange={e => setDraft({ ...draft, text: e.target.value })} /></label>
        {draft.options.map((option, i) => <label key={i}>Option {'ABCD'[i]}<input required maxLength={200} value={option} onChange={e => setDraft({ ...draft, options: draft.options.map((x, j) => j === i ? e.target.value : x) })} /></label>)}
        <div className="form-columns"><label>Correct answer<select aria-label="Correct answer" value={draft.correctIndex} onChange={e => setDraft({ ...draft, correctIndex: Number(e.target.value) })}>{[0, 1, 2, 3].map(i => <option key={i} value={i}>Option {'ABCD'[i]}</option>)}</select></label><label>Difficulty<select aria-label="Difficulty" value={draft.difficulty} onChange={e => setDraft({ ...draft, difficulty: e.target.value })}><option>Easy</option><option>Medium</option><option>Hard</option></select></label></div>
        <label>Hint<textarea aria-label="Hint" aria-describedby="question-hint-help" maxLength={500} value={draft.hint} onChange={e => setDraft({ ...draft, hint: e.target.value })} /></label><small id="question-hint-help">Give a question-specific clue without naming the answer or an option letter. Unchanged demo questions have built-in clues; other questions need a hint here.</small>
        <label>Explanation<textarea maxLength={1000} value={draft.explanation} onChange={e => setDraft({ ...draft, explanation: e.target.value })} /></label><button disabled={busy} className="button primary"><Plus size={16} />{draft.id ? 'Save changes' : 'Add question'}</button>{draft.id > 0 && <button type="button" className="text-button" onClick={() => setDraft({ ...blankQuestion, options: ['', '', '', ''] })}>Cancel editing</button>}
      </form>
      <section className="panel question-bank"><h2>Question bank <span className="count-pill">{questions.length}</span></h2>{questions.map(q => <div className="bank-row" key={q.id}><div><span className="subtle-tag">{q.difficulty} / {categories.find(c => c.id === q.categoryId)?.name}</span><h3>{q.text}</h3><p>Answer: {q.options[q.correctIndex]}</p></div><div className="row-actions"><button disabled={busy} className="icon-button" aria-label={`Edit question ${q.id}`} onClick={() => { setDraft({ ...q, options: [...q.options] }); window.scrollTo({ top: 0, behavior: 'smooth' }); }}><Edit3 size={16} /></button><button disabled={busy} className="icon-button danger" aria-label={`Delete question ${q.id}`} onClick={() => void remove('questions', q.id)}><Trash2 size={16} /></button></div></div>)}{!questions.length && <p className="empty-state">No questions yet. Add the first one here.</p>}</section>
    </div>}
    {tab === 'categories' && <div className="admin-grid"><form className="panel dialog-form admin-editor" onSubmit={save}><h2>{categoryDraft.id ? 'Edit category' : 'Add a category'}</h2><label>Name<input required maxLength={60} value={categoryDraft.name} onChange={e => setCategoryDraft({ ...categoryDraft, name: e.target.value })} /></label><label>Description<textarea maxLength={200} value={categoryDraft.description} onChange={e => setCategoryDraft({ ...categoryDraft, description: e.target.value })} /></label><button className="button primary" disabled={busy}>Save category</button>{categoryDraft.id > 0 && <button className="text-button" type="button" onClick={() => setCategoryDraft({ id: 0, name: '', description: '' })}>Cancel editing</button>}</form>
      <section className="panel question-bank"><h2>Your categories</h2>{categories.map(c => <div className="bank-row" key={c.id}><div><h3>{c.name}</h3><p>{c.questionCount} questions / {c.description}</p></div><div className="row-actions"><button className="icon-button" aria-label={`Edit ${c.name}`} onClick={() => setCategoryDraft(c)}><Edit3 size={16} /></button><button disabled={busy} className="icon-button danger" aria-label={`Delete ${c.name}`} onClick={() => void remove('categories', c.id)}><Trash2 size={16} /></button></div></div>)}</section></div>}
    {tab === 'users' && <section className="panel wide-panel"><h2>Registered players</h2><p className="table-note">Latest 200 registrations. Admin access is granted only through the server CLI.</p><div className="table-scroll"><table><thead><tr><th>Player</th><th>Email</th><th>Role</th></tr></thead><tbody>{users.map(u => <tr key={u.id}><td>{u.username}</td><td>{u.email}</td><td><span className="subtle-tag">{u.role}</span></td></tr>)}</tbody></table></div></section>}
  </div>;
}
