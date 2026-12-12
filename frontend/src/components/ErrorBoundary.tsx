import { Component, type ErrorInfo, type ReactNode } from 'react'

interface Props {
  children: ReactNode
}

interface State {
  error: Error | null
}

/** Catches render errors anywhere below it and shows a recoverable screen instead of a blank page. */
export default class ErrorBoundary extends Component<Props, State> {
  state: State = { error: null }

  static getDerivedStateFromError(error: Error): State {
    return { error }
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('Unhandled UI error:', error, info.componentStack)
  }

  render() {
    if (this.state.error) {
      return (
        <div style={{ minHeight: '100vh', display: 'grid', placeItems: 'center', background: 'var(--bg)' }}>
          <div className="card" style={{ maxWidth: 480, padding: 32, textAlign: 'center' }}>
            <div style={{ fontSize: 40, marginBottom: 8 }}>😵</div>
            <h2 style={{ margin: '0 0 8px' }}>Something went wrong</h2>
            <p className="muted" style={{ fontSize: 14 }}>{this.state.error.message}</p>
            <button className="btn btn-primary" style={{ marginTop: 16 }} onClick={() => window.location.assign('/tasks')}>
              Back to tasks
            </button>
          </div>
        </div>
      )
    }
    return this.props.children
  }
}
