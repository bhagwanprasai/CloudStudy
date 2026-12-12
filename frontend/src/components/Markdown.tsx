import { useMemo } from 'react'
import { marked } from 'marked'
import DOMPurify from 'dompurify'

/** Renders markdown to sanitized HTML. Raw HTML in the source is escaped. */
export default function Markdown({ source }: { source: string }) {
  const html = useMemo(() => {
    const raw = marked.parse(source ?? '', { async: false, breaks: true, gfm: true })
    return DOMPurify.sanitize(raw)
  }, [source])
  return <div className="md" dangerouslySetInnerHTML={{ __html: html }} />
}
