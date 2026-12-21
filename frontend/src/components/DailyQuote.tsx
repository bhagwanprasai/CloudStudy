import { useEffect, useRef, useState } from 'react'
import { QUOTES } from '../data/quotes'

/** The day's quote, picked deterministically by date. Shuffle steps through the rest. */
export default function DailyQuote() {
  const [offset, setOffset] = useState(0)
  const [copied, setCopied] = useState(false)
  const copyTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)

  useEffect(() => {
    return () => {
      if (copyTimer.current !== undefined) clearTimeout(copyTimer.current)
    }
  }, [])

  const dailyIndex = Math.floor(Date.now() / 86400000) % QUOTES.length
  const quote = QUOTES[(dailyIndex + offset) % QUOTES.length]

  const clearCopyTimer = () => {
    if (copyTimer.current !== undefined) clearTimeout(copyTimer.current)
  }

  const showAnother = () => {
    setOffset((current) => current + 1)
    setCopied(false)
    clearCopyTimer()
  }

  const copyQuote = async () => {
    try {
      await navigator.clipboard.writeText(`"${quote.text}" — ${quote.author}`)
      setCopied(true)
      clearCopyTimer()
      copyTimer.current = setTimeout(() => setCopied(false), 1500)
    } catch {
      setCopied(false)
    }
  }

  return (
    <figure
      style={{
        margin: '0 0 16px',
        maxWidth: 720,
        background: 'transparent',
        borderLeft: '3px solid var(--accent)',
        padding: '4px 0 4px 18px',
      }}
    >
      <blockquote
        style={{
          margin: 0,
          fontFamily: "'Newsreader Variable', Georgia, serif",
          fontStyle: 'italic',
          fontSize: 20,
          lineHeight: 1.5,
          color: 'var(--text)',
        }}
      >
        {quote.text}
      </blockquote>
      <figcaption
        style={{
          marginTop: 8,
          color: 'var(--text-dim)',
          fontSize: 12,
          letterSpacing: '0.08em',
          textTransform: 'uppercase',
        }}
      >
        <cite style={{ fontStyle: 'normal' }}>{quote.author}</cite>
      </figcaption>
      <div style={{ display: 'flex', gap: 8, marginTop: 12 }}>
        <button
          type="button"
          className="btn btn-ghost btn-sm"
          onClick={showAnother}
          aria-label="Show another quote"
        >
          🎲 Another
        </button>
        <button
          type="button"
          className="btn btn-ghost btn-sm"
          onClick={() => void copyQuote()}
          aria-label="Copy quote to clipboard"
        >
          {copied ? '✓ Copied' : '⧉ Copy'}
        </button>
      </div>
    </figure>
  )
}
