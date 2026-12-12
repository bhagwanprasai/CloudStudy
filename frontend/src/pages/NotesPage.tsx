import { useCallback, useEffect, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { api, ApiError } from '../api/client'
import type { Note, NoteColor, PagedResult, Task } from '../api/types'
import Markdown from '../components/Markdown'

const NOTE_COLORS: Record<NoteColor, string> = {
  Default: '#ffffff',
  Red: '#fee2e2',
  Orange: '#ffedd5',
  Yellow: '#fef9c3',
  Green: '#dcfce7',
  Blue: '#dbeafe',
  Purple: '#ede9fe',
  Gray: '#f3f4f6',
}

type View = 'active' | 'archived' | 'trash'

export default function NotesPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const [view, setView] = useState<View>('active')
  const [notes, setNotes] = useState<Note[]>([])
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [draft, setDraft] = useState<{ title: string; content: string; color: NoteColor; tags: string; taskId: string }>({ title: '', content: '', color: 'Default', tags: '', taskId: '' })
  const [search, setSearch] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const [preview, setPreview] = useState(false)
  const [openTasks, setOpenTasks] = useState<Task[]>([])

  const viewParam = view === 'active' ? 'Active' : view === 'archived' ? 'Archived' : 'Trash'

  const load = useCallback(async () => {
    try {
      const params = new URLSearchParams({ view: viewParam, pageSize: '100' })
      if (search.trim()) params.set('search', search.trim())
      const res = await api<PagedResult<Note>>(`/api/notes?${params}`)
      setNotes(res.items)
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Failed to load notes')
    }
  }, [viewParam, search])

  useEffect(() => { load() }, [load])

  // Open tasks for the link-to-task dropdown
  useEffect(() => {
    api<PagedResult<Task>>('/api/tasks?pageSize=100&includeCompleted=false&sortBy=title')
      .then(r => setOpenTasks(r.items))
      .catch(() => setOpenTasks([]))
  }, [])

  const selected = notes.find(n => n.id === selectedId) ?? null

  // Deep link: /notes?note=<id> selects that note
  const noteParam = searchParams.get('note')
  useEffect(() => {
    if (!noteParam) return
    api<Note>(`/api/notes/${noteParam}`)
      .then(n => {
        setNotes(prev => (prev.some(p => p.id === n.id) ? prev : [n, ...prev]))
        setSelectedId(n.id)
      })
      .catch(() => { })
      .finally(() => {
        const next = new URLSearchParams(searchParams)
        next.delete('note')
        setSearchParams(next, { replace: true })
      })
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [noteParam])

  useEffect(() => {
    if (selected) {
      setDraft({
        title: selected.title,
        content: selected.content,
        color: selected.color,
        tags: selected.tags.join(', '),
        taskId: selected.taskId ?? '',
      })
      setPreview(false)
    }
  }, [selected?.id]) // eslint-disable-line react-hooks/exhaustive-deps

  async function createNote() {
    try {
      const created = await api<Note>('/api/notes', {
        method: 'POST',
        body: JSON.stringify({ title: 'Untitled note', content: '' }),
      })
      await load()
      setSelectedId(created.id)
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not create note')
    }
  }

  async function saveNote() {
    if (!selected) return
    setSaving(true)
    setError(null)
    try {
      await api(`/api/notes/${selected.id}`, {
        method: 'PUT',
        body: JSON.stringify({
          title: draft.title.trim() || 'Untitled note',
          content: draft.content,
          color: draft.color,
          tags: draft.tags.split(',').map(t => t.trim()).filter(Boolean),
          taskId: draft.taskId || null,
          isPinned: selected.isPinned,
        }),
      })
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not save note')
    } finally {
      setSaving(false)
    }
  }

  async function action(action: string, id: string) {
    try {
      await api(`/api/notes/${id}/${action}`, { method: 'POST' })
      if (action === 'archive' || action === 'unarchive') setSelectedId(null)
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : `Could not ${action} note`)
    }
  }

  async function trashOrDelete(note: Note) {
    try {
      if (view === 'trash') {
        if (!window.confirm('Delete this note permanently?')) return
        await api(`/api/notes/${note.id}?permanent=true`, { method: 'DELETE' })
      } else {
        await api(`/api/notes/${note.id}`, { method: 'DELETE' })
      }
      setSelectedId(null)
      await load()
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Operation failed')
    }
  }

  const linkedTask = draft.taskId ? openTasks.find(t => t.id === draft.taskId) : undefined

  return (
    <>
      <div className="page-head">
        <div>
          <h1>Notes</h1>
          <div className="sub">Markdown notes with full-text search</div>
        </div>
        <button className="btn btn-primary" onClick={createNote}>+ New note</button>
      </div>

      <div style={{ display: 'flex', gap: 10, marginBottom: 14, flexWrap: 'wrap', alignItems: 'center' }}>
        <div className="tabs" style={{ marginBottom: 0 }}>
          {(['active', 'archived', 'trash'] as View[]).map(v => (
            <button key={v} className={`tab${view === v ? ' active' : ''}`}
              onClick={() => { setView(v); setSelectedId(null) }}>
              {v[0].toUpperCase() + v.slice(1)}
            </button>
          ))}
        </div>
        <input className="input" style={{ maxWidth: 260 }} placeholder="Search notes…"
          value={search} onChange={e => setSearch(e.target.value)} />
      </div>

      {error && <div className="error-banner">{error}</div>}

      <div className="notes-layout">
        <div className="card" style={{ maxHeight: 'calc(100vh - 180px)', overflowY: 'auto' }}>
          {notes.length === 0
            ? <div className="empty">No notes{view === 'trash' ? ' in trash' : ''} yet.</div>
            : notes.map(n => (
              <div key={n.id} className={`note-card${n.id === selectedId ? ' selected' : ''}`}
                style={{ borderLeftColor: NOTE_COLORS[n.color] === '#ffffff' ? 'transparent' : NOTE_COLORS[n.color], background: NOTE_COLORS[n.color] }}
                onClick={() => setSelectedId(n.id)}>
                <h4>{n.isPinned ? '📌 ' : ''}{n.taskId ? '🔗 ' : ''}{n.title || 'Untitled'}</h4>
                <p>{n.content || '—'}</p>
              </div>
            ))}
        </div>

        <div className="card note-editor" style={{ padding: 16, minHeight: 420 }}>
          {!selected ? (
            <div className="empty">Select a note, or create a new one.</div>
          ) : (
            <>
              <div style={{ display: 'flex', justifyContent: 'space-between', gap: 8, alignItems: 'center', marginBottom: 8 }}>
                <input className="input" style={{ fontWeight: 700, fontSize: 16 }} value={draft.title}
                  onChange={e => setDraft(d => ({ ...d, title: e.target.value }))} placeholder="Title" />
                <div className="seg" role="tablist" aria-label="Editor mode">
                  <button role="tab" aria-selected={!preview} className={!preview ? 'active' : ''} onClick={() => setPreview(false)}>Write</button>
                  <button role="tab" aria-selected={preview} className={preview ? 'active' : ''} onClick={() => setPreview(true)}>Preview</button>
                </div>
                <button className="btn btn-primary btn-sm" onClick={saveNote} disabled={saving}>
                  {saving ? 'Saving…' : 'Save'}
                </button>
              </div>

              {preview ? (
                <div style={{ minHeight: 220, padding: '4px 2px' }}>
                  {draft.content.trim() ? <Markdown source={draft.content} /> : <p className="muted">Nothing to preview yet.</p>}
                </div>
              ) : (
                <textarea value={draft.content} onChange={e => setDraft(d => ({ ...d, content: e.target.value }))}
                  placeholder="Write in markdown… (**bold**, *italic*, lists, code blocks, links)" />
              )}

              <div style={{ display: 'flex', gap: 10, marginTop: 10, alignItems: 'center', flexWrap: 'wrap' }}>
                <input className="input" style={{ flex: 1, minWidth: 180 }} value={draft.tags}
                  onChange={e => setDraft(d => ({ ...d, tags: e.target.value }))}
                  placeholder="Tags, comma separated" aria-label="Tags" />
                <select className="input" style={{ flex: 1, minWidth: 180 }} value={draft.taskId}
                  onChange={e => setDraft(d => ({ ...d, taskId: e.target.value }))} aria-label="Link to task">
                  <option value="">No linked task</option>
                  {openTasks.map(t => <option key={t.id} value={t.id}>{t.title}</option>)}
                </select>
              </div>
              {linkedTask && (
                <div style={{ marginTop: 8 }}>
                  <span className="muted" style={{ fontSize: 12 }}>Linked task: </span>
                  <span className="chip" style={{ background: 'var(--accent-soft)', color: 'var(--accent)' }}>{linkedTask.title}</span>
                </div>
              )}

              <div style={{ display: 'flex', gap: 6, margin: '12px 0', alignItems: 'center', flexWrap: 'wrap' }}>
                {(Object.keys(NOTE_COLORS) as NoteColor[]).map(c => (
                  <button key={c} className={`swatch${draft.color === c ? ' selected' : ''}`}
                    style={{ background: NOTE_COLORS[c] }} title={c} aria-label={`Colour ${c}`}
                    onClick={() => setDraft(d => ({ ...d, color: c }))} />
                ))}
              </div>

              <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                <button className="btn btn-ghost btn-sm" onClick={() => action(selected.isPinned ? 'unpin' : 'pin', selected.id)}>
                  {selected.isPinned ? 'Unpin' : '📌 Pin'}
                </button>
                {view !== 'trash' && (
                  <button className="btn btn-ghost btn-sm" onClick={() => action(selected.isArchived ? 'unarchive' : 'archive', selected.id)}>
                    {selected.isArchived ? 'Unarchive' : 'Archive'}
                  </button>
                )}
                {view === 'trash' && (
                  <button className="btn btn-ghost btn-sm" onClick={() => action('restore', selected.id)}>Restore</button>
                )}
                <button className="btn btn-danger btn-sm" onClick={() => trashOrDelete(selected)}>
                  {view === 'trash' ? 'Delete forever' : 'Move to trash'}
                </button>
              </div>
            </>
          )}
        </div>
      </div>
    </>
  )
}
