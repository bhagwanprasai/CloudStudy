import { useCallback, useEffect, useState } from 'react'
import { api, ApiError } from '../api/client'
import type { Note, NoteColor, PagedResult } from '../api/types'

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
  const [view, setView] = useState<View>('active')
  const [notes, setNotes] = useState<Note[]>([])
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [draft, setDraft] = useState<{ title: string; content: string; color: NoteColor; tags: string }>({ title: '', content: '', color: 'Default', tags: '' })
  const [search, setSearch] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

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

  const selected = notes.find(n => n.id === selectedId) ?? null

  useEffect(() => {
    if (selected) {
      setDraft({
        title: selected.title,
        content: selected.content,
        color: selected.color,
        tags: selected.tags.join(', '),
      })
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
          taskId: selected.taskId,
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
                <h4>{n.isPinned ? '📌 ' : ''}{n.title || 'Untitled'}</h4>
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
                <button className="btn btn-primary btn-sm" onClick={saveNote} disabled={saving}>
                  {saving ? 'Saving…' : 'Save'}
                </button>
              </div>

              <textarea value={draft.content} onChange={e => setDraft(d => ({ ...d, content: e.target.value }))}
                placeholder="Write in markdown…" />

              <input className="input" style={{ marginTop: 10 }} value={draft.tags}
                onChange={e => setDraft(d => ({ ...d, tags: e.target.value }))}
                placeholder="Tags, comma separated" aria-label="Tags" />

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
