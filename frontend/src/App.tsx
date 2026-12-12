import { useEffect, useMemo, useState, type FormEvent, type ReactNode } from 'react'
import {
  api,
  type Branch,
  type BranchDueReport,
  type Course,
  type DailyCollection,
  type Program,
  type StudentLedger,
  type StudentPage,
} from './api'
import { currentDhakaDate, formatDateTime, formatMoney } from './format'
import './App.css'

type Screen = 'overview' | 'branches' | 'programs' | 'enrollment' | 'students' | 'branch-dues' | 'collections'

const navigation: { id: Screen; label: string; caption: string }[] = [
  { id: 'overview', label: 'Overview', caption: 'Workspace' },
  { id: 'branches', label: 'Branches', caption: 'Locations and receipt codes' },
  { id: 'programs', label: 'Programs & Courses', caption: 'Programs and course fees' },
  { id: 'enrollment', label: 'Enrollment', caption: 'Register a student' },
  { id: 'students', label: 'Students', caption: 'Balances and payments' },
  { id: 'branch-dues', label: 'Branch dues', caption: 'Due by program' },
  { id: 'collections', label: 'Collections', caption: 'Daily report' },
]

function errorMessage(error: unknown): string {
  // API failures are Error objects; unexpected thrown values still get a useful UI message.
  return error instanceof Error
    ? error.message
    : 'Something went wrong. Please try again.'
}

function newCourseDraft() {
  // Draft IDs keep rows stable while users add, edit, or remove course inputs.
  return { id: crypto.randomUUID(), name: '', currentFee: '' }
}

function App() {
  // App owns navigation and shared branch/catalog context; each screen owns its workflow state.
  const [screen, setScreen] = useState<Screen>('overview')
  const [branches, setBranches] = useState<Branch[]>([])
  const [branchLoading, setBranchLoading] = useState(true)
  const [branchError, setBranchError] = useState('')
  const [selectedBranchId, setSelectedBranchId] = useState(
    () => localStorage.getItem('selectedBranchId') ?? '',
  )
  // Start in night mode unless the cashier has already chosen a theme.
  const [nightMode, setNightMode] = useState(
    () => localStorage.getItem('themeMode') !== 'light',
  )
  const [branchRevision, setBranchRevision] = useState(0)
  const [programs, setPrograms] = useState<Program[]>([])
  const [programLoading, setProgramLoading] = useState(true)
  const [programError, setProgramError] = useState('')
  const [programRevision, setProgramRevision] = useState(0)
  const [selectedStudentId, setSelectedStudentId] = useState('')
  const [notice, setNotice] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)

  // Load branch context from the API; retain a saved selection only if it still exists.
  useEffect(() => {
    const controller = new AbortController()

    api.getBranches(controller.signal)
      .then((items) => {
        setBranches(items)
        const savedBranchId = localStorage.getItem('selectedBranchId')
        const initialBranchId = items.some((branch) => branch.id === savedBranchId)
          ? savedBranchId ?? ''
          : items[0]?.id ?? ''
        setSelectedBranchId(initialBranchId)
      })
      .catch((error: unknown) => {
        if (!controller.signal.aborted) setBranchError(errorMessage(error))
      })
      .finally(() => {
        if (!controller.signal.aborted) setBranchLoading(false)
      })

    return () => controller.abort()
  }, [branchRevision])

  // Keep the cashier's branch choice available when they move between screens.
  useEffect(() => {
    if (selectedBranchId) localStorage.setItem('selectedBranchId', selectedBranchId)
    else localStorage.removeItem('selectedBranchId')
  }, [selectedBranchId])

  // Persist the theme choice so the interface keeps the same appearance after reload.
  useEffect(() => {
    localStorage.setItem('themeMode', nightMode ? 'dark' : 'light')
  }, [nightMode])

  useEffect(() => {
    const controller = new AbortController()

    // Load the shared catalog so program management and enrollment use the same current fees.
    api.getPrograms(controller.signal)
      .then(setPrograms)
      .catch((error: unknown) => {
        if (!controller.signal.aborted) setProgramError(errorMessage(error))
      })
      .finally(() => {
        if (!controller.signal.aborted) setProgramLoading(false)
      })

    return () => controller.abort()
  }, [programRevision])

  const selectedBranch = branches.find((branch) => branch.id === selectedBranchId)
  // The API returns catalogs for every branch; only show programs for the active cashier branch.
  const branchPrograms = useMemo(
    () => programs.filter((program) => program.branchId === selectedBranchId),
    [programs, selectedBranchId],
  )

  function handleBranchCreated(branch: Branch) {
    // Avoid a second fetch after creation and immediately move the cashier into the new branch.
    setBranches((current) => [...current, branch].sort((a, b) => a.code.localeCompare(b.code)))
    setSelectedBranchId(branch.id)
    setSelectedStudentId('')
    setBranchError('')
    setNotice({ kind: 'success', text: `${branch.name} was created with receipt code ${branch.code}.` })
  }

  function showSuccess(text: string) {
    setNotice({ kind: 'success', text })
  }

  function refreshCatalog() {
    // Bumping the revision triggers a fresh request after a catalog write or a retry.
    setProgramLoading(true)
    setProgramError('')
    setProgramRevision((value) => value + 1)
  }

  return (
    <div className="app-shell" data-theme={nightMode ? 'dark' : 'light'}>
      <header className="topbar">
        <a className="brand" href="#" onClick={(event) => {
          event.preventDefault()
          setScreen('overview')
        }}>
          <span className="brand-mark" aria-hidden="true">FL</span>
          <span>
            <strong>FeeLedger</strong>
            <small>Training institute</small>
          </span>
        </a>

        <div className="header-controls">
          <div className="branch-context">
            <label htmlFor="active-branch">Cashier branch</label>
            <select
              id="active-branch"
              value={selectedBranchId}
              onChange={(event) => {
                setSelectedBranchId(event.target.value)
                setSelectedStudentId('')
                setNotice(null)
              }}
              disabled={branchLoading || branches.length === 0}
            >
              <option value="">
                {branchLoading ? 'Loading branches...' : branches.length === 0 ? 'Create a branch to get started' : 'Select a branch'}
              </option>
              {branches.map((branch) => (
                <option key={branch.id} value={branch.id}>
                  {branch.code} · {branch.name}
                </option>
              ))}
            </select>
          </div>
          <button
            className="night-mode-toggle"
            type="button"
            aria-label="Night mode"
            aria-pressed={nightMode}
            onClick={() => setNightMode((enabled) => !enabled)}
          >
            <span aria-hidden="true">{nightMode ? '☾' : '☼'}</span>
            Night mode
          </button>
        </div>
      </header>

      <div className="workspace">
        <aside className="sidebar" aria-label="Main navigation">
          <p className="sidebar-label">WORKSPACE</p>
          <nav className="main-nav">
            {navigation.map((item) => (
              <button
                className={`nav-item ${screen === item.id ? 'is-active' : ''}`}
                key={item.id}
                type="button"
                aria-current={screen === item.id ? 'page' : undefined}
                onClick={() => {
                  setScreen(item.id)
                  setSelectedStudentId('')
                  setNotice(null)
                }}
              >
                <span className="nav-indicator" aria-hidden="true" />
                <span>
                  <strong>{item.label}</strong>
                  <small>{item.caption}</small>
                </span>
              </button>
            ))}
          </nav>
          <div className="sidebar-note">
            <span className="status-dot" aria-hidden="true" />
            <span>Branch-aware ledger</span>
          </div>
        </aside>

        <main className="main-content">
          <div className="page-heading">
            <div>
              <p className="eyebrow">FEE MANAGEMENT</p>
              <h1>{navigation.find((item) => item.id === screen)?.label ?? 'Overview'}</h1>
              <p className="page-subtitle">
                {selectedBranch
                  ? `Working in ${selectedBranch.name}`
                  : 'Choose or create a branch to begin'}
              </p>
            </div>
            {selectedBranch && (
              <div className="branch-chip">
                <span className="chip-code">{selectedBranch.code}</span>
                <span>{selectedBranch.name}</span>
              </div>
            )}
          </div>

          {branchError && (
            <StatusMessage kind="error" title="Could not load branches" message={branchError}>
              <button className="button button-secondary button-small" type="button" onClick={() => {
                setBranchLoading(true)
                setBranchError('')
                setBranchRevision((value) => value + 1)
              }}>
                Retry
              </button>
            </StatusMessage>
          )}
          {notice && (
            <StatusMessage
              kind={notice.kind}
              title={notice.kind === 'success' ? 'Saved' : 'Action failed'}
              message={notice.text}
              onDismiss={() => setNotice(null)}
            />
          )}

          {screen === 'overview' && (
            <OverviewScreen
              branch={selectedBranch}
              branchCount={branches.length}
              programCount={branchPrograms.length}
              onNavigate={setScreen}
            />
          )}
          {screen === 'branches' && (
            <BranchesScreen
              branches={branches}
              loading={branchLoading}
              loadError={branchError}
              onBranchCreated={handleBranchCreated}
            />
          )}
          {screen === 'programs' && (
            <ProgramsScreen
              branchId={selectedBranchId}
              branchCount={branches.length}
              branchLoading={branchLoading}
              branchError={branchError}
              branchPrograms={branchPrograms}
              catalogLoading={programLoading}
              catalogError={programError}
              onCreateBranch={() => setScreen('branches')}
              onCatalogChanged={refreshCatalog}
              showSuccess={showSuccess}
            />
          )}
          {screen === 'enrollment' && (
            <EnrollmentScreen
              key={selectedBranchId}
              branchId={selectedBranchId}
              programs={branchPrograms}
              programsLoading={programLoading}
              programsError={programError}
              onCatalogRetry={refreshCatalog}
              onEnrolled={(student) => {
                setSelectedStudentId(student.id)
                setScreen('students')
                showSuccess(`Enrollment saved. Receipt ledger created for ${student.name}.`)
              }}
            />
          )}
          {screen === 'students' && (
            <StudentsScreen
              key={selectedBranchId}
              branchId={selectedBranchId}
              selectedStudentId={selectedStudentId}
              onOpenStudent={setSelectedStudentId}
              onBack={() => setSelectedStudentId('')}
            />
          )}
          {screen === 'branch-dues' && (
            <BranchDueReportScreen key={selectedBranchId} branchId={selectedBranchId} />
          )}
          {screen === 'collections' && (
            <CollectionsScreen key={selectedBranchId} branchId={selectedBranchId} />
          )}
        </main>
      </div>
    </div>
  )
}

// The overview provides branch context and shortcuts into the cashier's common tasks.
function OverviewScreen({
  branch,
  branchCount,
  programCount,
  onNavigate,
}: {
  branch?: Branch
  branchCount: number
  programCount: number
  onNavigate: (screen: Screen) => void
}) {
  return (
    <div className="page-stack">
      <section className="welcome-panel">
        <div>
          <p className="eyebrow eyebrow-light">CASHIER WORKSPACE</p>
          <h2>{branch ? `Welcome to ${branch.name}` : 'Start by setting up a branch'}</h2>
          <p>
            Manage course fees, enroll students, track balances, and reconcile
            daily collections from one place.
          </p>
        </div>
        <button className="button button-light" type="button" onClick={() => onNavigate(branch ? 'enrollment' : 'branches')}>
          {branch ? 'Enroll a student' : 'Create a branch'}
          <span aria-hidden="true">→</span>
        </button>
      </section>

      <div className="summary-grid">
        <SummaryCard label="Available branches" value={String(branchCount).padStart(2, '0')} detail="Receipt-code locations" />
        <SummaryCard label="Programs in branch" value={String(programCount).padStart(2, '0')} detail={branch?.name ?? 'Select a branch'} />
        <SummaryCard label="Cashier access" value="Ready" detail="No login required" />
      </div>

      <section className="panel">
        <div className="section-heading">
          <div>
            <p className="eyebrow">QUICK ACTIONS</p>
            <h2>Continue with your workflow</h2>
          </div>
        </div>
        <div className="quick-actions">
          <QuickAction title="Set up course fees" description="Create a program or update a course price." onClick={() => onNavigate('programs')} />
          <QuickAction title="Register a student" description="Enroll against this branch's active catalog." onClick={() => onNavigate('enrollment')} />
          <QuickAction title="Review branch dues" description="See outstanding balances grouped by program." onClick={() => onNavigate('branch-dues')} />
          <QuickAction title="Review collection" description="View receipts and reversals by day." onClick={() => onNavigate('collections')} />
        </div>
      </section>
    </div>
  )
}

function BranchesScreen({
  branches,
  loading,
  loadError,
  onBranchCreated,
}: {
  branches: Branch[]
  loading: boolean
  loadError: string
  onBranchCreated: (branch: Branch) => void
}) {
  const [branchName, setBranchName] = useState('')
  const [savingBranch, setSavingBranch] = useState(false)
  const [error, setError] = useState('')

  async function submitBranch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    setSavingBranch(true)
    try {
      const branch = await api.createBranch(branchName.trim())
      setBranchName('')
      onBranchCreated(branch)
    } catch (requestError) {
      setError(errorMessage(requestError))
    } finally {
      setSavingBranch(false)
    }
  }

  return (
    <div className="page-stack">
      {error && <StatusMessage kind="error" title="Branch could not be saved" message={error} />}
      <section className="panel">
        <SectionHeading eyebrow="LOCATION" title="Create a branch" description="Each branch receives its own two-digit receipt prefix." />
        <form className="inline-form branch-create-form" onSubmit={submitBranch}>
          <label className="field field-grow">
            <span>Branch name</span>
            <input
              required
              maxLength={120}
              value={branchName}
              onChange={(event) => setBranchName(event.target.value)}
              placeholder="e.g. Dhanmondi Branch"
            />
          </label>
          <button className="button button-primary" type="submit" disabled={savingBranch || loading || Boolean(loadError)}>
            {savingBranch ? 'Creating…' : 'Create branch'}
          </button>
        </form>
      </section>

      <section className="panel">
        <SectionHeading eyebrow="LOCATIONS" title="Existing branches" description="Select the cashier branch using the dropdown above." />
        {loading ? (
          <LoadingState label="Loading branches…" />
        ) : loadError ? null : branches.length === 0 ? (
          <EmptyState title="No branches yet" message="Create a branch to start adding programs and courses." />
        ) : (
          <div className="table-scroll">
            <table>
              <thead>
                <tr><th>Receipt code</th><th>Branch</th></tr>
              </thead>
              <tbody>
                {branches.map((branch) => (
                  <tr key={branch.id}><td>{branch.code}</td><td><strong>{branch.name}</strong></td></tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </div>
  )
}

function ProgramsScreen({
  branchId,
  branchCount,
  branchLoading,
  branchError,
  branchPrograms,
  catalogLoading,
  catalogError,
  onCreateBranch,
  onCatalogChanged,
  showSuccess,
}: {
  branchId: string
  branchCount: number
  branchLoading: boolean
  branchError: string
  branchPrograms: Program[]
  catalogLoading: boolean
  catalogError: string
  onCreateBranch: () => void
  onCatalogChanged: () => void
  showSuccess: (message: string) => void
}) {
  const [programName, setProgramName] = useState('')
  const [courseDrafts, setCourseDrafts] = useState([newCourseDraft()])
  const [savingProgram, setSavingProgram] = useState(false)
  const [error, setError] = useState('')

  async function submitProgram(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    if (!branchId) {
      setError('Create or select a branch before adding a program.')
      return
    }

    const courses = courseDrafts.map((course) => ({
      name: course.name.trim(),
      currentFee: Number(course.currentFee),
    }))
    if (courses.some((course) => !course.name || !Number.isInteger(course.currentFee) || course.currentFee <= 0)) {
      setError('Give every course a name and a positive whole-taka fee.')
      return
    }

    setSavingProgram(true)
    try {
      await api.createProgram({ branchId, name: programName.trim(), courses })
      setProgramName('')
      setCourseDrafts([newCourseDraft()])
      onCatalogChanged()
      showSuccess('Program and its initial courses were created.')
    } catch (requestError) {
      setError(errorMessage(requestError))
    } finally {
      setSavingProgram(false)
    }
  }

  async function saveCourseFee(course: Course, fee: number) {
    setError('')
    try {
      // The API updates current catalog pricing; existing enrollment fee snapshots remain unchanged.
      await api.updateCourseFee(course.id, fee)
      onCatalogChanged()
      showSuccess(`${course.name} fee updated. Existing student balances are unchanged.`)
    } catch (requestError) {
      setError(errorMessage(requestError))
    }
  }

  function updateCourseDraft(id: string, field: 'name' | 'currentFee', value: string) {
    setCourseDrafts((current) =>
      current.map((course) => course.id === id ? { ...course, [field]: value } : course),
    )
  }

  return (
    <div className="page-stack">
      {error && <StatusMessage kind="error" title="Catalog could not be saved" message={error} />}
      <section className="panel">
        <SectionHeading
          eyebrow="COURSE CATALOG"
          title="Create a program"
          description="Choose the cashier branch above and add at least one course. Fees are used for new enrollments; existing fee snapshots stay fixed."
        />
        {branchLoading ? (
          <LoadingState label="Loading branches…" />
        ) : branchError ? null : branchCount === 0 ? (
          <EmptyState title="Create a branch first" message="A program must belong to a branch.">
            <button className="button button-secondary button-small" type="button" onClick={onCreateBranch}>Go to Branches</button>
          </EmptyState>
        ) : !branchId ? (
          <EmptyState title="Select a branch first" message="Choose a cashier branch above to add its programs and courses." />
        ) : (
          <form className="form-stack" onSubmit={submitProgram}>
            <label className="field">
              <span>Program name</span>
              <input
                required
                maxLength={160}
                value={programName}
                onChange={(event) => setProgramName(event.target.value)}
                placeholder="e.g. Software Development"
              />
            </label>
            <div className="course-draft-list">
              {courseDrafts.map((course, index) => (
                <div className="course-draft" key={course.id}>
                  <label className="field field-grow">
                    <span>Course {index + 1}</span>
                    <input
                      required
                      maxLength={160}
                      value={course.name}
                      onChange={(event) => updateCourseDraft(course.id, 'name', event.target.value)}
                      placeholder="Course name"
                    />
                  </label>
                  <label className="field fee-input">
                    <span>Fee (BDT)</span>
                    <input
                      required
                      type="number"
                      min="1"
                      step="1"
                      value={course.currentFee}
                      onChange={(event) => updateCourseDraft(course.id, 'currentFee', event.target.value)}
                      placeholder="12000"
                    />
                  </label>
                  {courseDrafts.length > 1 && (
                    <button
                      className="icon-button remove-course"
                      type="button"
                      aria-label={`Remove course ${index + 1}`}
                      onClick={() => setCourseDrafts((current) => current.filter((item) => item.id !== course.id))}
                    >
                      ×
                    </button>
                  )}
                </div>
              ))}
            </div>
            <div className="form-actions">
              <button className="button button-secondary" type="button" onClick={() => setCourseDrafts((current) => [...current, newCourseDraft()])}>
                Add another course
              </button>
              <button className="button button-primary" type="submit" disabled={savingProgram}>
                {savingProgram ? 'Saving…' : 'Create program'}
              </button>
            </div>
          </form>
        )}
      </section>

      {branchId && <section className="panel">
        <SectionHeading eyebrow="CURRENT FEES" title="Manage course fees" description="A fee change affects future enrollments only." />
        {catalogError && (
          <StatusMessage kind="error" title="Could not load catalog" message={catalogError}>
            <button className="button button-secondary button-small" type="button" onClick={onCatalogChanged}>Retry</button>
          </StatusMessage>
        )}
        {catalogLoading ? (
          <LoadingState label="Loading programs and courses…" />
        ) : branchLoading ? (
          <LoadingState label="Loading branches…" />
        ) : branchError || !branchId ? null : branchPrograms.length === 0 ? (
          <EmptyState title="No programs in this branch" message="Create a program above to start the course catalog." />
        ) : (
          <div className="program-list">
            {branchPrograms.map((program) => (
              <article className="program-card" key={program.id}>
                <div className="program-card-heading">
                  <div>
                    <p className="eyebrow">PROGRAM</p>
                    <h3>{program.name}</h3>
                  </div>
                  <span className="count-pill">{program.courses.length} courses</span>
                </div>
                <div className="course-price-list">
                  {program.courses.map((course) => {
                    // Include the saved fee in the key so a catalog refresh resets the editor draft.
                    return <CourseFeeEditor key={`${course.id}-${course.currentFee}`} course={course} onSave={saveCourseFee} />
                  })}
                </div>
              </article>
            ))}
          </div>
        )}
      </section>}
    </div>
  )
}

// Keeps the unsaved fee edit local until the user submits it.
function CourseFeeEditor({
  course,
  onSave,
}: {
  course: Course
  onSave: (course: Course, fee: number) => Promise<void>
}) {
  const [fee, setFee] = useState(String(course.currentFee))
  const [saving, setSaving] = useState(false)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const nextFee = Number(fee)
    if (!Number.isInteger(nextFee) || nextFee <= 0) return
    setSaving(true)
    try {
      await onSave(course, nextFee)
    } finally {
      setSaving(false)
    }
  }

  return (
    <form className="course-price-row" onSubmit={submit}>
      <span className="course-price-name">{course.name}</span>
      <span className="muted-value">Current: {formatMoney(course.currentFee)}</span>
      <label className="visually-hidden" htmlFor={`fee-${course.id}`}>New fee for {course.name}</label>
      <input
        id={`fee-${course.id}`}
        className="compact-number"
        type="number"
        min="1"
        step="1"
        value={fee}
        onChange={(event) => setFee(event.target.value)}
        aria-label={`New fee for ${course.name}`}
      />
      <button className="button button-secondary button-small" type="submit" disabled={saving || Number(fee) === course.currentFee}>
        {saving ? 'Saving…' : 'Update'}
      </button>
    </form>
  )
}

// Enrollment previews fees from the selected catalog; the API recalculates totals when saving.
function EnrollmentScreen({
  branchId,
  programs,
  programsLoading,
  programsError,
  onCatalogRetry,
  onEnrolled,
}: {
  branchId: string
  programs: Program[]
  programsLoading: boolean
  programsError: string
  onCatalogRetry: () => void
  onEnrolled: (student: StudentLedger) => void
}) {
  const [programId, setProgramId] = useState('')
  const [name, setName] = useState('')
  const [mobile, setMobile] = useState('')
  const [discountPercent, setDiscountPercent] = useState('0')
  const [courseIds, setCourseIds] = useState<string[]>([])
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)

  const selectedProgram = programs.find((program) => program.id === programId)
  const selectedCourses = selectedProgram?.courses.filter((course) => courseIds.includes(course.id)) ?? []
  const totalFee = selectedCourses.reduce((sum, course) => sum + course.currentFee, 0)
  const percentage = Number(discountPercent)
  const discountValid = Number.isFinite(percentage) && percentage >= 0 && percentage <= 100
  // Use the same whole-taka midpoint-up rounding as the backend for a helpful preview.
  const discountAmount = discountValid ? Math.round(totalFee * percentage / 100) : 0
  const payableAmount = totalFee - discountAmount

  function toggleCourse(courseId: string, checked: boolean) {
    setCourseIds((current) => checked
      ? [...current, courseId]
      : current.filter((id) => id !== courseId))
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setError('')
    if (!branchId) {
      setError('Select a branch before enrolling a student.')
      return
    }
    if (!selectedProgram || courseIds.length === 0) {
      setError('Select a program and at least one course.')
      return
    }
    if (!discountValid) {
      setError('Discount must be between 0 and 100 percent.')
      return
    }

    setSaving(true)
    try {
      const student = await api.createStudent({
        branchId,
        programId,
        name: name.trim(),
        mobile: mobile.trim(),
        discountPercent: percentage,
        courseIds,
      })
      onEnrolled(student)
    } catch (requestError) {
      setError(errorMessage(requestError))
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="page-stack">
      <section className="panel">
        <SectionHeading
          eyebrow="NEW ENROLLMENT"
          title="Register a student"
          description="Choose the student's program and courses. The fee preview is saved as an enrollment snapshot."
        />
        {error && <StatusMessage kind="error" title="Enrollment not saved" message={error} />}
        {programsError && (
          <StatusMessage kind="error" title="Could not load programs" message={programsError}>
            <button className="button button-secondary button-small" type="button" onClick={onCatalogRetry}>Retry</button>
          </StatusMessage>
        )}
        {!branchId ? (
          <EmptyState title="Select a branch first" message="Choose a cashier branch above before creating an enrollment." />
        ) : programsLoading ? (
          <LoadingState label="Loading this branch's program catalog…" />
        ) : programs.length === 0 ? (
          <EmptyState title="No programs available" message="Create a program and its courses in Setup before enrolling students." />
        ) : (
          <form className="enrollment-layout" onSubmit={submit}>
            <div className="form-stack">
              <label className="field">
                <span>Student name</span>
                <input required maxLength={160} value={name} onChange={(event) => setName(event.target.value)} />
              </label>
              <label className="field">
                <span>Mobile number</span>
                <input required type="tel" maxLength={32} value={mobile} onChange={(event) => setMobile(event.target.value)} placeholder="01XXXXXXXXX" />
              </label>
              <label className="field">
                <span>Program</span>
                <select required value={programId} onChange={(event) => {
                  setProgramId(event.target.value)
                  setCourseIds([])
                }}>
                  <option value="">Select a program</option>
                  {programs.map((program) => <option key={program.id} value={program.id}>{program.name}</option>)}
                </select>
              </label>
              <fieldset className="course-choice">
                <legend>Courses</legend>
                {!selectedProgram ? (
                  <p className="helper-text">Select a program to see its courses.</p>
                ) : selectedProgram.courses.length === 0 ? (
                  <p className="helper-text">This program has no courses yet.</p>
                ) : selectedProgram.courses.map((course) => (
                  <label className="course-choice-row" key={course.id}>
                    <input
                      type="checkbox"
                      checked={courseIds.includes(course.id)}
                      onChange={(event) => toggleCourse(course.id, event.target.checked)}
                    />
                    <span>{course.name}</span>
                    <strong>{formatMoney(course.currentFee)}</strong>
                  </label>
                ))}
              </fieldset>
              <label className="field discount-field">
                <span>Discount (%)</span>
                <input
                  type="number"
                  min="0"
                  max="100"
                  step="0.01"
                  required
                  value={discountPercent}
                  onChange={(event) => setDiscountPercent(event.target.value)}
                />
                <small>Enter a value from 0 to 100. At most two decimal places are accepted.</small>
              </label>
              <button className="button button-primary" type="submit" disabled={saving}>
                {saving ? 'Saving enrollment…' : 'Create enrollment'}
              </button>
            </div>

            <aside className="fee-preview" aria-label="Enrollment fee preview">
              <p className="eyebrow">FEE SUMMARY</p>
              <h3>Enrollment total</h3>
              <div className="preview-row"><span>Selected courses</span><strong>{selectedCourses.length}</strong></div>
              <div className="preview-row"><span>Total fee</span><strong>{formatMoney(totalFee)}</strong></div>
              <div className="preview-row"><span>Discount</span><strong>− {formatMoney(discountAmount)}</strong></div>
              <div className="preview-total"><span>Payable</span><strong>{formatMoney(payableAmount)}</strong></div>
              <p className="helper-text">The backend recalculates and validates these amounts when you save.</p>
            </aside>
          </form>
        )}
      </section>
    </div>
  )
}

// Search is sent to the server so matching happens across branches before pagination.
function StudentsScreen({
  branchId,
  selectedStudentId,
  onOpenStudent,
  onBack,
}: {
  branchId: string
  selectedStudentId: string
  onOpenStudent: (studentId: string) => void
  onBack: () => void
}) {
  const [page, setPage] = useState(1)
  const [searchInput, setSearchInput] = useState('')
  const [search, setSearch] = useState('')
  const [data, setData] = useState<StudentPage | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const pageSize = 20
  const [reloadVersion, setReloadVersion] = useState(0)

  useEffect(() => {
    if (!branchId || selectedStudentId) return
    const controller = new AbortController()
    // Aborting on query/page changes prevents an older response replacing the current results.
    api.getStudents({ page, pageSize, search }, controller.signal)
      .then(setData)
      .catch((requestError: unknown) => {
        if (!controller.signal.aborted) setError(errorMessage(requestError))
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false)
      })
    return () => controller.abort()
  }, [branchId, page, pageSize, search, selectedStudentId, reloadVersion])

  if (selectedStudentId) {
    return (
      <StudentDetailScreen
        studentId={selectedStudentId}
        cashierBranchId={branchId}
        onBack={() => {
          setLoading(true)
          setError('')
          onBack()
        }}
      />
    )
  }

  function submitSearch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setLoading(true)
    setError('')
    setPage(1)
    setSearch(searchInput.trim())
    setReloadVersion((value) => value + 1)
  }

  const totalPages = data ? Math.max(1, Math.ceil(data.totalCount / pageSize)) : 1

  return (
    <div className="page-stack">
      <section className="panel">
        <div className="section-heading section-heading-row">
          <div>
            <p className="eyebrow">STUDENT REGISTER</p>
            <h2>Students and balances</h2>
            <p className="section-description">Search all branches by name or mobile number. Payments are recorded at the selected cashier branch.</p>
          </div>
          {data && <span className="count-pill">{data.totalCount} students</span>}
        </div>
        {!branchId ? (
          <EmptyState title="Select a branch first" message="Choose a cashier branch above to see its student register." />
        ) : (
          <>
            <form className="search-form" onSubmit={submitSearch}>
              <label className="search-box">
                <span className="visually-hidden">Search students by name or mobile</span>
                <span className="search-icon" aria-hidden="true">⌕</span>
                <input
                  value={searchInput}
                  onChange={(event) => setSearchInput(event.target.value)}
                  placeholder="Search name or mobile number"
                  maxLength={100}
                />
              </label>
              <button className="button button-primary" type="submit">Search</button>
              {search && <button className="button button-text" type="button" onClick={() => {
                setLoading(true)
                setError('')
                setSearch('')
                setSearchInput('')
                setPage(1)
              }}>Clear</button>}
            </form>
            {error && (
              <StatusMessage kind="error" title="Could not load students" message={error}>
                <button className="button button-secondary button-small" type="button" onClick={() => {
                  setLoading(true)
                  setError('')
                  setReloadVersion((value) => value + 1)
                }}>Retry</button>
              </StatusMessage>
            )}
            {loading ? (
              <LoadingState label="Loading student balances…" />
            ) : data?.items.length ? (
              <>
                <div className="table-scroll">
                  <table>
                    <thead>
                      <tr>
                        <th>Student</th>
                        <th>Enrollment branch</th>
                        <th>Program</th>
                        <th className="numeric">Payable</th>
                        <th className="numeric">Paid</th>
                        <th className="numeric">Due</th>
                        <th><span className="visually-hidden">Actions</span></th>
                      </tr>
                    </thead>
                    <tbody>
                      {data.items.map((student) => (
                        <tr key={student.id}>
                          <td>
                            <strong>{student.name}</strong>
                            <small className="table-subtext">{student.mobile}</small>
                          </td>
                          <td>{student.branchName}</td>
                          <td>{student.programName}</td>
                          <td className="numeric">{formatMoney(student.payableAmount)}</td>
                          <td className="numeric">{formatMoney(student.paidAmount)}</td>
                          <td className={`numeric ${student.dueAmount > 0 ? 'amount-due' : 'amount-settled'}`}>{formatMoney(student.dueAmount)}</td>
                          <td className="action-cell">
                            <button className="button button-secondary button-small" type="button" onClick={() => onOpenStudent(student.id)}>
                              View ledger
                            </button>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                <div className="pagination">
                  <span>Page {page} of {totalPages}</span>
                  <div>
                    <button className="button button-secondary button-small" type="button" disabled={page <= 1} onClick={() => {
                      setLoading(true)
                      setError('')
                      setPage((value) => value - 1)
                    }}>Previous</button>
                    <button className="button button-secondary button-small" type="button" disabled={page >= totalPages} onClick={() => {
                      setLoading(true)
                      setError('')
                      setPage((value) => value + 1)
                    }}>Next</button>
                  </div>
                </div>
              </>
            ) : (
              <EmptyState
                title={search ? 'No matching students' : 'No students enrolled yet'}
                message={search ? 'Try another name or mobile number.' : 'Enroll a student to start building this branch ledger.'}
              />
            )}
          </>
        )}
      </section>
    </div>
  )
}

// Shows an enrollment snapshot and its full payment audit history, including reversals.
function StudentDetailScreen({
  studentId,
  cashierBranchId,
  onBack,
}: {
  studentId: string
  cashierBranchId: string
  onBack: () => void
}) {
  const [student, setStudent] = useState<StudentLedger | null>(null)
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState('')
  const [paymentAmount, setPaymentAmount] = useState('')
  const [paymentError, setPaymentError] = useState('')
  const [actionMessage, setActionMessage] = useState('')
  const [saving, setSaving] = useState(false)
  const [reloadVersion, setReloadVersion] = useState(0)
  const [reversalPaymentId, setReversalPaymentId] = useState('')
  const [reversalReason, setReversalReason] = useState('')

  useEffect(() => {
    const controller = new AbortController()
    api.getStudent(studentId, controller.signal)
      .then(setStudent)
      .catch((requestError: unknown) => {
        if (!controller.signal.aborted) setLoadError(errorMessage(requestError))
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false)
      })
    return () => controller.abort()
  }, [studentId, reloadVersion])

  async function submitPayment(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setPaymentError('')
    setActionMessage('')
    if (!student) return
    if (!cashierBranchId) {
      setPaymentError('Select a cashier branch before taking payment.')
      return
    }

    const amount = Number(paymentAmount)
    if (!Number.isInteger(amount) || amount <= 0) {
      setPaymentError('Enter a positive whole-taka payment amount.')
      return
    }
    if (amount > student.dueAmount) {
      setPaymentError(`Payment cannot exceed the current due of ${formatMoney(student.dueAmount)}.`)
      return
    }

    setSaving(true)
    try {
      const payment = await api.createPayment(student.id, cashierBranchId, amount)
      setPaymentAmount('')
      setActionMessage(`Payment received. Receipt ${payment.receiptNumber}.`)
      setReloadVersion((value) => value + 1)
    } catch (requestError) {
      setPaymentError(errorMessage(requestError))
    } finally {
      setSaving(false)
    }
  }

  async function submitReversal(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setPaymentError('')
    setActionMessage('')
    if (!reversalPaymentId || !reversalReason.trim()) {
      setPaymentError('A reason is required to reverse a payment.')
      return
    }
    if (!student || !cashierBranchId) {
      setPaymentError('Select a cashier branch before reversing a payment.')
      return
    }

    setSaving(true)
    try {
      await api.reversePayment(reversalPaymentId, cashierBranchId, reversalReason.trim())
      setActionMessage('Payment reversed. The student’s due has been recalculated.')
      setReversalPaymentId('')
      setReversalReason('')
      setReloadVersion((value) => value + 1)
    } catch (requestError) {
      setPaymentError(errorMessage(requestError))
    } finally {
      setSaving(false)
    }
  }

  if (loading) return <LoadingState label="Loading the student ledger…" />
  if (loadError) {
    return (
      <section className="panel">
        <button className="button button-text back-button" type="button" onClick={onBack}>← Back to students</button>
        <StatusMessage kind="error" title="Could not load student ledger" message={loadError}>
          <button className="button button-secondary button-small" type="button" onClick={() => {
            setLoading(true)
            setLoadError('')
            setReloadVersion((value) => value + 1)
          }}>Retry</button>
        </StatusMessage>
      </section>
    )
  }
  if (!student) return <EmptyState title="Student not found" message="The selected enrollment could not be loaded." />

  return (
    <div className="page-stack">
      <section className="panel">
        <button className="button button-text back-button" type="button" onClick={onBack}>← Back to students</button>
        <div className="student-heading">
          <div>
            <p className="eyebrow">STUDENT LEDGER</p>
            <h2>{student.name}</h2>
            <p className="section-description">{student.mobile} · Enrolled at {student.branchName} · {student.courses.length} selected courses</p>
          </div>
          <span className={`status-pill ${student.dueAmount === 0 ? 'status-settled' : 'status-due'}`}>
            {student.dueAmount === 0 ? 'Settled' : 'Balance due'}
          </span>
        </div>
        {paymentError && <StatusMessage kind="error" title="Payment action not completed" message={paymentError} />}
        {actionMessage && <StatusMessage kind="success" title="Ledger updated" message={actionMessage} />}

        <div className="summary-grid ledger-summary">
          <SummaryCard label="Total course fees" value={formatMoney(student.totalFeeAtEnrollment)} detail={`${student.courses.length} courses at enrollment`} />
          <SummaryCard label="Discount" value={formatMoney(student.discountAmount)} detail={`${student.discountPercent}% applied`} />
          <SummaryCard label="Total paid" value={formatMoney(student.paidAmount)} detail="Excludes reversed payments" />
          <SummaryCard label="Current due" value={formatMoney(student.dueAmount)} detail="Payable less active payments" emphasis />
        </div>
      </section>

      <section className="panel">
        <SectionHeading eyebrow="ENROLLMENT BREAKDOWN" title="Course-wise fees" description="These enrollment-time fee snapshots do not change when the catalog is updated." />
        <div className="table-scroll">
          <table>
            <thead><tr><th>Course</th><th className="numeric">Fee at enrollment</th></tr></thead>
            <tbody>
              {student.courses.map((course) => (
                <tr key={course.courseId}>
                  <td>{course.courseName}</td>
                  <td className="numeric">{formatMoney(course.feeAtEnrollment)}</td>
                </tr>
              ))}
            </tbody>
            <tfoot>
              <tr><th>Payable after discount</th><th className="numeric">{formatMoney(student.payableAmount)}</th></tr>
            </tfoot>
          </table>
        </div>
      </section>

      <section className="panel">
        <SectionHeading eyebrow="COLLECT PAYMENT" title="Take a payment" description="The server checks the current due again before accepting payment." />
        {student.dueAmount === 0 ? (
          <EmptyState title="No amount due" message="This enrollment is fully paid. Reversed payments, if any, remain in the audit history below." />
        ) : (
          <form className="inline-form payment-form" onSubmit={submitPayment}>
            <label className="field fee-input">
              <span>Amount (BDT)</span>
              <input
                required
                type="number"
                min="1"
                max={student.dueAmount}
                step="1"
                value={paymentAmount}
                onChange={(event) => setPaymentAmount(event.target.value)}
                disabled={!cashierBranchId || saving}
              />
            </label>
            <p className="helper-text payment-limit">Maximum: {formatMoney(student.dueAmount)}</p>
            <button className="button button-primary" type="submit" disabled={!cashierBranchId || saving}>
              {saving ? 'Recording…' : 'Record payment'}
            </button>
          </form>
        )}
      </section>

      <section className="panel">
        <SectionHeading eyebrow="AUDIT HISTORY" title="Payments and receipts" description="Reversals are retained with their reason and timestamp; receipts are never reused." />
        {student.payments.length === 0 ? (
          <EmptyState title="No payments yet" message="Payments received for this student will appear here." />
        ) : (
          <div className="payment-history">
            {student.payments.map((payment) => (
              <article className="payment-card" key={payment.id}>
                <div className="payment-card-main">
                  <div>
                    <strong>{payment.receiptNumber}</strong>
                    <small>{formatDateTime(payment.receivedAtUtc)} · Collected at {payment.branchName}</small>
                  </div>
                  <strong>{formatMoney(payment.amount)}</strong>
                  <span className={`status-pill ${payment.reversedAtUtc ? 'status-reversed' : 'status-active'}`}>
                    {payment.reversedAtUtc ? 'Reversed' : 'Active'}
                  </span>
                  {!payment.reversedAtUtc && (
                    <button
                      className="button button-danger button-small"
                      type="button"
                      disabled={!cashierBranchId || saving}
                      onClick={() => {
                        setReversalPaymentId(payment.id)
                        setReversalReason('')
                        setPaymentError('')
                      }}
                    >
                      Reverse
                    </button>
                  )}
                </div>
                {payment.reversedAtUtc && (
                  <p className="reversal-note">
                    Reversed {formatDateTime(payment.reversedAtUtc)} at {payment.reversalBranchName} · {payment.reversalReason}
                  </p>
                )}
                {reversalPaymentId === payment.id && (
                  <form className="reversal-form" onSubmit={submitReversal}>
                    <p>This reverses the full payment and restores the amount to the student's due.</p>
                    <label className="field">
                      <span>Reason for reversal</span>
                      <input
                        required
                        maxLength={500}
                        value={reversalReason}
                        onChange={(event) => setReversalReason(event.target.value)}
                        placeholder="Explain why this payment is being reversed"
                      />
                    </label>
                    <div className="form-actions">
                      <button className="button button-secondary button-small" type="button" onClick={() => setReversalPaymentId('')}>Cancel</button>
                      <button className="button button-danger button-small" type="submit" disabled={saving || !cashierBranchId}>
                        {saving ? 'Reversing…' : 'Confirm reversal'}
                      </button>
                    </div>
                  </form>
                )}
              </article>
            ))}
          </div>
        )}
      </section>
    </div>
  )
}

// The selected calendar date is interpreted by the API in Asia/Dhaka time.
function CollectionsScreen({ branchId }: { branchId: string }) {
  const [date, setDate] = useState(currentDhakaDate)
  const [requestedDate, setRequestedDate] = useState(date)
  const [report, setReport] = useState<DailyCollection | null>(null)
  const [loading, setLoading] = useState(Boolean(branchId))
  const [error, setError] = useState('')
  const [reloadVersion, setReloadVersion] = useState(0)

  useEffect(() => {
    if (!branchId || !requestedDate) return
    const controller = new AbortController()
    api.getDailyCollection(branchId, requestedDate, controller.signal)
      .then(setReport)
      .catch((requestError: unknown) => {
        if (!controller.signal.aborted) setError(errorMessage(requestError))
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false)
      })
    return () => controller.abort()
  }, [branchId, requestedDate, reloadVersion])

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setLoading(true)
    setError('')
    setReport(null)
    setRequestedDate(date)
    setReloadVersion((value) => value + 1)
  }

  return (
    <div className="page-stack">
      <section className="panel">
        <SectionHeading eyebrow="BRANCH REPORT" title="Daily collection" description="The date is interpreted in the Asia/Dhaka time zone." />
        {!branchId ? (
          <EmptyState title="Select a branch first" message="Choose the cashier branch to view its collection report." />
        ) : (
          <form className="inline-form report-filter" onSubmit={submit}>
            <label className="field">
              <span>Collection date</span>
              <input required type="date" value={date} onChange={(event) => setDate(event.target.value)} />
            </label>
            <button className="button button-primary" type="submit">Run report</button>
          </form>
        )}
        {error && (
          <StatusMessage kind="error" title="Could not load collection report" message={error}>
            <button className="button button-secondary button-small" type="button" onClick={() => {
              setLoading(true)
              setError('')
              setReport(null)
              setReloadVersion((value) => value + 1)
            }}>Retry</button>
          </StatusMessage>
        )}
      </section>

      {loading ? (
        <LoadingState label="Loading daily collection…" />
      ) : report ? (
        <>
          <div className="summary-grid collection-summary">
            <SummaryCard label="Gross received" value={formatMoney(report.grossReceivedAmount)} detail={`${report.paymentCount} payments`} />
            <SummaryCard label="Reversed" value={`− ${formatMoney(report.reversedAmount)}`} detail={`${report.reversalCount} reversals`} />
            <SummaryCard label="Net collection" value={formatMoney(report.netCollectionAmount)} detail={`${report.date} · ${report.timeZone}`} emphasis />
          </div>
          <section className="panel">
            <SectionHeading eyebrow="RECEIPTS" title="Payments received" description="Receipts remain on their received date even if reversed later." />
            {report.payments.length === 0 ? (
              <EmptyState title="No payments received" message="There were no receipts for this branch on the selected day." />
            ) : (
              <div className="table-scroll">
                <table>
                  <thead><tr><th>Receipt</th><th>Received (Dhaka)</th><th className="numeric">Amount</th></tr></thead>
                  <tbody>
                    {report.payments.map((payment) => (
                      <tr key={payment.paymentId}>
                        <td><strong>{payment.receiptNumber}</strong></td>
                        <td>{formatDateTime(payment.receivedAtUtc)}</td>
                        <td className="numeric">{formatMoney(payment.amount)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
          <section className="panel">
            <SectionHeading eyebrow="REVERSALS" title="Payments reversed" description="Reversals are subtracted on the day they were processed." />
            {report.reversalEvents.length === 0 ? (
              <EmptyState title="No reversals processed" message="There were no payment reversals for this branch on the selected day." />
            ) : (
              <div className="table-scroll">
                <table>
                  <thead><tr><th>Receipt</th><th>Reversed (Dhaka)</th><th>Reason</th><th className="numeric">Amount</th></tr></thead>
                  <tbody>
                    {report.reversalEvents.map((reversal) => (
                      <tr key={`${reversal.paymentId}-${reversal.reversedAtUtc}`}>
                        <td><strong>{reversal.receiptNumber}</strong></td>
                        <td>{formatDateTime(reversal.reversedAtUtc)}</td>
                        <td>{reversal.reason}</td>
                        <td className="numeric amount-due">− {formatMoney(reversal.amount)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>
        </>
      ) : branchId && !error ? (
        <LoadingState label="Preparing report…" />
      ) : null}
    </div>
  )
}

// Show current balances for students enrolled in the selected branch, grouped by program.
function BranchDueReportScreen({ branchId }: { branchId: string }) {
  const [report, setReport] = useState<BranchDueReport | null>(null)
  const [loading, setLoading] = useState(Boolean(branchId))
  const [error, setError] = useState('')
  const [reloadVersion, setReloadVersion] = useState(0)

  useEffect(() => {
    if (!branchId) return
    const controller = new AbortController()

    api.getBranchDueReport(branchId, controller.signal)
      .then(setReport)
      .catch((requestError: unknown) => {
        if (!controller.signal.aborted) setError(errorMessage(requestError))
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false)
      })

    return () => controller.abort()
  }, [branchId, reloadVersion])

  function retry() {
    setLoading(true)
    setError('')
    setReport(null)
    setReloadVersion((value) => value + 1)
  }

  return (
    <div className="page-stack">
      <section className="panel">
        <SectionHeading
          eyebrow="BRANCH REPORT"
          title="Outstanding dues by program"
          description="Current student balances are grouped by their enrollment program."
        />
        {!branchId && (
          <EmptyState
            title="Select a branch first"
            message="Choose a branch to view its enrolled students' outstanding balances."
          />
        )}
        {error && (
          <StatusMessage kind="error" title="Could not load branch due report" message={error}>
            <button className="button button-secondary button-small" type="button" onClick={retry}>
              Retry
            </button>
          </StatusMessage>
        )}
      </section>

      {loading ? (
        <LoadingState label="Loading branch due report…" />
      ) : report ? (
        <>
          <div className="summary-grid due-summary">
            <SummaryCard
              label="Total outstanding"
              value={formatMoney(report.totalDue)}
              detail={report.branchName}
              emphasis
            />
            <SummaryCard
              label="Enrolled students"
              value={String(report.studentCount)}
              detail="Includes fully paid students"
            />
            <SummaryCard
              label="Programs"
              value={String(report.programs.length)}
              detail="With enrolled students"
            />
          </div>
          <section className="panel">
            <SectionHeading
              eyebrow="PROGRAM BREAKDOWN"
              title="Outstanding balance"
              description="Reversed payments do not reduce a student's due."
            />
            {report.programs.length === 0 ? (
              <EmptyState
                title="No enrolled students"
                message="There are no program balances to report for this branch."
              />
            ) : (
              <div className="table-scroll">
                <table>
                  <thead>
                    <tr>
                      <th>Program</th>
                      <th className="numeric">Students</th>
                      <th className="numeric">Total due</th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.programs.map((program) => (
                      <tr key={program.programId}>
                        <td><strong>{program.programName}</strong></td>
                        <td className="numeric">{program.studentCount}</td>
                        <td className={`numeric ${program.totalDue === 0 ? 'amount-settled' : 'amount-due'}`}>
                          {formatMoney(program.totalDue)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                  <tfoot>
                    <tr>
                      <th colSpan={2} scope="row">Branch total</th>
                      <th className="numeric">{formatMoney(report.totalDue)}</th>
                    </tr>
                  </tfoot>
                </table>
              </div>
            )}
          </section>
        </>
      ) : branchId && !error ? (
        <LoadingState label="Preparing report…" />
      ) : null}
    </div>
  )
}

// Shared presentation components keep loading, empty, error, and section layouts consistent.
function SectionHeading({
  eyebrow,
  title,
  description,
}: {
  eyebrow: string
  title: string
  description?: string
}) {
  return (
    <div className="section-heading">
      <div>
        <p className="eyebrow">{eyebrow}</p>
        <h2>{title}</h2>
        {description && <p className="section-description">{description}</p>}
      </div>
    </div>
  )
}

function SummaryCard({
  label,
  value,
  detail,
  emphasis = false,
}: {
  label: string
  value: string
  detail: string
  emphasis?: boolean
}) {
  return (
    <article className={`summary-card ${emphasis ? 'summary-card-emphasis' : ''}`}>
      <p>{label}</p>
      <strong>{value}</strong>
      <small>{detail}</small>
    </article>
  )
}

function QuickAction({
  title,
  description,
  onClick,
}: {
  title: string
  description: string
  onClick: () => void
}) {
  return (
    <button className="quick-action" type="button" onClick={onClick}>
      <span className="quick-action-arrow" aria-hidden="true">↗</span>
      <strong>{title}</strong>
      <span>{description}</span>
    </button>
  )
}

function StatusMessage({
  kind,
  title,
  message,
  children,
  onDismiss,
}: {
  kind: 'success' | 'error'
  title: string
  message: string
  children?: ReactNode
  onDismiss?: () => void
}) {
  return (
    <div className={`status-message status-message-${kind}`} role={kind === 'error' ? 'alert' : 'status'}>
      <span className="status-message-icon" aria-hidden="true">{kind === 'success' ? '✓' : '!'}</span>
      <div className="status-message-copy">
        <strong>{title}</strong>
        <p>{message}</p>
      </div>
      {children}
      {onDismiss && (
        <button className="icon-button status-dismiss" type="button" aria-label="Dismiss message" onClick={onDismiss}>×</button>
      )}
    </div>
  )
}

function LoadingState({ label }: { label: string }) {
  return (
    <div className="loading-state" role="status" aria-live="polite">
      <span className="loading-indicator" aria-hidden="true" />
      <span>{label}</span>
    </div>
  )
}

function EmptyState({ title, message, children }: { title: string; message: string; children?: ReactNode }) {
  return (
    <div className="empty-state">
      <span className="empty-state-mark" aria-hidden="true">—</span>
      <strong>{title}</strong>
      <p>{message}</p>
      {children}
    </div>
  )
}

export default App
