import './App.css'

function App() {
  return (
    <main className="app-shell">
      <header className="app-header">
        <p className="eyebrow">Training Institute</p>
        <h1>Student Fee &amp; Due Ledger</h1>
      </header>

      <section className="setup-notice" aria-labelledby="setup-title">
        <h2 id="setup-title">Project scaffold ready</h2>
        <p>
          The React application is set up. Enrollment, fee management, and
          payment features will be added in the next steps.
        </p>
      </section>
    </main>
  )
}

export default App
