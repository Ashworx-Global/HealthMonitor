import Markdown, { type Components } from 'react-markdown'

/**
 * Summaries can contain AI-written text, so rendering stays inert: raw HTML (including the
 * managed-block markers) is skipped, links do not navigate the app window, and remote images are never fetched.
 */
const components: Components = {
  a: ({ children, href }) => <span className="md-link" title={href}>{children}</span>,
  img: ({ alt }) => <span className="md-image">[image: {alt || 'not shown'}]</span>,
}

export function SummaryMarkdown({ text }: { text: string }) {
  return <div className="summary markdown"><Markdown skipHtml components={components}>{text}</Markdown></div>
}
