import { Component, type ErrorInfo, type ReactNode } from 'react'

/**
 * Catches errors while a page renders, so one broken screen shows a message instead of a blank page
 * (CLAUDE.md: loading, error and empty states). Moving to another page (resetKey) clears it.
 */
type Props = { resetKey: string; children: ReactNode }
type State = { failed: boolean; resetKey: string }

export class ErrorBoundary extends Component<Props, State> {
  state: State = { failed: false, resetKey: this.props.resetKey }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  static getDerivedStateFromProps(props: Props, state: State): Partial<State> | null {
    return props.resetKey !== state.resetKey ? { failed: false, resetKey: props.resetKey } : null
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    // Only the error and component stack (no user data); visible in the browser console for diagnosis.
    console.error('Page error', error, info.componentStack)
  }

  render() {
    if (!this.state.failed) return this.props.children
    return (
      <section className="card" role="alert">
        <h2>Something went wrong</h2>
        <p>This page stopped working. Reload it to try again. If you were in a class, it keeps running for your students.</p>
        <div className="actions">
          <button type="button" onClick={() => window.location.reload()}>
            Reload page
          </button>
        </div>
      </section>
    )
  }
}
