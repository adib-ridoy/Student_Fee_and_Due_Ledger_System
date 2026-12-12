import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import {
  api,
  type Branch,
  type BranchDueReport,
  type DailyCollection,
  type Program,
  type StudentLedger,
  type StudentPage,
} from './api'
import App from './App'

// Replace only the HTTP boundary; tests still render and operate the real cashier screens.
vi.mock('./api', () => ({
  api: {
    getBranches: vi.fn(),
    createBranch: vi.fn(),
    getPrograms: vi.fn(),
    createProgram: vi.fn(),
    updateCourseFee: vi.fn(),
    getStudents: vi.fn(),
    createStudent: vi.fn(),
    getStudent: vi.fn(),
    createPayment: vi.fn(),
    reversePayment: vi.fn(),
    getDailyCollection: vi.fn(),
    getBranchDueReport: vi.fn(),
  },
}))

const branch: Branch = { id: 'branch-1', name: 'Dhaka Branch', code: '01' }
const program: Program = {
  id: 'program-1',
  branchId: branch.id,
  branchName: branch.name,
  name: 'Software Development',
  courses: [
    { id: 'course-1', trainingProgramId: 'program-1', name: 'Backend Basics', currentFee: 10_000 },
    { id: 'course-2', trainingProgramId: 'program-1', name: 'Frontend Basics', currentFee: 5_000 },
  ],
}
const payment = {
  id: 'payment-1',
  studentId: 'student-1',
  branchId: branch.id,
  branchName: branch.name,
  amount: 2_500,
  receiptNumber: '0100000001',
  receivedAtUtc: '2026-03-14T06:00:00Z',
  reversalBranchId: null,
  reversalBranchName: null,
  reversedAtUtc: null,
  reversalReason: null,
}
const ledger: StudentLedger = {
  id: 'student-1',
  branchId: branch.id,
  branchName: branch.name,
  programId: program.id,
  name: 'Amina Rahman',
  mobile: '01700000000',
  discountPercent: 0,
  totalFeeAtEnrollment: 10_000,
  discountAmount: 0,
  payableAmount: 10_000,
  paidAmount: payment.amount,
  dueAmount: 7_500,
  courses: [{ courseId: 'course-1', courseName: 'Backend Basics', feeAtEnrollment: 10_000 }],
  payments: [payment],
}
const studentPage: StudentPage = {
  items: [{
    id: ledger.id,
    branchId: branch.id,
    branchName: branch.name,
    programId: program.id,
    programName: program.name,
    name: ledger.name,
    mobile: ledger.mobile,
    discountPercent: ledger.discountPercent,
    payableAmount: ledger.payableAmount,
    paidAmount: ledger.paidAmount,
    dueAmount: ledger.dueAmount,
  }],
  page: 1,
  pageSize: 20,
  totalCount: 1,
}
const collection: DailyCollection = {
  branchId: branch.id,
  branchName: branch.name,
  date: '2026-03-14',
  timeZone: 'Asia/Dhaka',
  grossReceivedAmount: 1_500,
  reversedAmount: 250,
  netCollectionAmount: 1_250,
  paymentCount: 1,
  reversalCount: 1,
  payments: [{
    paymentId: payment.id,
    receiptNumber: payment.receiptNumber,
    amount: 1_500,
    receivedAtUtc: '2026-03-14T06:00:00Z',
  }],
  reversalEvents: [{
    paymentId: payment.id,
    receiptNumber: payment.receiptNumber,
    amount: 250,
    reversedAtUtc: '2026-03-14T07:00:00Z',
    reason: 'Duplicate entry',
  }],
}
const branchDueReport: BranchDueReport = {
  branchId: branch.id,
  branchName: branch.name,
  studentCount: 3,
  totalDue: 165,
  programs: [
    { programId: 'program-alpha', programName: 'Alpha Program', studentCount: 2, totalDue: 125 },
    { programId: 'program-beta', programName: 'Beta Program', studentCount: 1, totalDue: 40 },
  ],
}

function mockResolvedApiDefaults() {
  vi.mocked(api.getBranches).mockResolvedValue([branch])
  vi.mocked(api.getPrograms).mockResolvedValue([program])
  vi.mocked(api.getStudents).mockResolvedValue(studentPage)
  vi.mocked(api.getStudent).mockResolvedValue(ledger)
  vi.mocked(api.createStudent).mockResolvedValue(ledger)
  vi.mocked(api.createPayment).mockResolvedValue(payment)
  vi.mocked(api.reversePayment).mockResolvedValue(payment)
  vi.mocked(api.getDailyCollection).mockResolvedValue(collection)
  vi.mocked(api.getBranchDueReport).mockResolvedValue(branchDueReport)
}

async function openStudentLedger() {
  const user = userEvent.setup()
  render(<App />)
  await user.click(screen.getByRole('button', { name: /Students/ }))
  await user.click(await screen.findByRole('button', { name: 'View ledger' }))
  await screen.findByRole('heading', { name: ledger.name })
  return user
}

beforeEach(() => {
  vi.resetAllMocks()
  localStorage.clear()
  mockResolvedApiDefaults()
})

describe('cashier workflows', () => {
  it('guides a new user from programs to branch creation and selects the new branch', async () => {
    vi.mocked(api.getBranches).mockResolvedValue([])
    vi.mocked(api.getPrograms).mockResolvedValue([])
    vi.mocked(api.createBranch).mockResolvedValue(branch)
    const user = userEvent.setup()
    render(<App />)

    await user.click(screen.getByRole('button', { name: /Programs & Courses/ }))
    expect(await screen.findByText('A program must belong to a branch.')).toBeInTheDocument()
    expect(screen.queryByLabelText('Program name')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Go to Branches' }))
    expect(screen.getByRole('heading', { name: 'Branches' })).toBeInTheDocument()
    expect(screen.queryByLabelText('Program name')).not.toBeInTheDocument()

    await user.type(screen.getByLabelText('Branch name'), 'Dhaka Branch')
    await user.click(screen.getByRole('button', { name: 'Create branch' }))
    expect(api.createBranch).toHaveBeenCalledWith('Dhaka Branch')
    const branchTable = await screen.findByRole('table')
    expect(within(branchTable).getByText('Dhaka Branch')).toBeInTheDocument()
    expect(within(branchTable).getByText('01')).toBeInTheDocument()
    expect(screen.getByLabelText('Cashier branch')).toHaveValue(branch.id)

    await user.click(screen.getByRole('button', { name: /Programs & Courses/ }))
    expect(screen.getByLabelText('Program name')).toBeInTheDocument()
    expect(screen.queryByLabelText('Branch name')).not.toBeInTheDocument()
  })

  it('manages programs and course fees for the selected branch', async () => {
    const otherBranch: Branch = { id: 'branch-2', name: 'Chattogram Branch', code: '02' }
    const otherProgram: Program = {
      ...program,
      id: 'program-2',
      branchId: otherBranch.id,
      branchName: otherBranch.name,
      name: 'Design',
      courses: [{ id: 'course-3', trainingProgramId: 'program-2', name: 'Design Basics', currentFee: 4_000 }],
    }
    vi.mocked(api.getBranches).mockResolvedValue([branch, otherBranch])
    vi.mocked(api.getPrograms).mockResolvedValue([program, otherProgram])
    vi.mocked(api.createProgram).mockResolvedValue(otherProgram)
    vi.mocked(api.updateCourseFee).mockResolvedValue({ ...otherProgram.courses[0], currentFee: 5_000 })
    const user = userEvent.setup()
    render(<App />)

    await user.click(screen.getByRole('button', { name: /Programs & Courses/ }))
    await screen.findByRole('heading', { name: program.name })
    expect(screen.queryByRole('heading', { name: otherProgram.name })).not.toBeInTheDocument()
    await user.selectOptions(screen.getByLabelText('Cashier branch'), otherBranch.id)
    expect(await screen.findByRole('heading', { name: otherProgram.name })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: program.name })).not.toBeInTheDocument()

    await user.type(screen.getByLabelText('Program name'), 'New Program')
    await user.type(screen.getByLabelText('Course 1'), 'New Course')
    await user.type(screen.getByLabelText('Fee (BDT)'), '3000')
    await user.click(screen.getByRole('button', { name: 'Create program' }))
    await waitFor(() => expect(api.createProgram).toHaveBeenCalledWith({
      branchId: otherBranch.id,
      name: 'New Program',
      courses: [{ name: 'New Course', currentFee: 3_000 }],
    }))

    const feeInput = await screen.findByLabelText('New fee for Design Basics')
    await user.clear(feeInput)
    await user.type(feeInput, '5000')
    await user.click(screen.getByRole('button', { name: 'Update' }))
    await waitFor(() => expect(api.updateCourseFee).toHaveBeenCalledWith('course-3', 5_000))
  })

  it('does not claim that branches are missing when loading them fails', async () => {
    vi.mocked(api.getBranches)
      .mockRejectedValueOnce(new Error('Branch service unavailable'))
      .mockResolvedValueOnce([branch])
    const user = userEvent.setup()
    render(<App />)

    expect(await screen.findByText('Branch service unavailable')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: /Programs & Courses/ }))
    expect(screen.queryByText('A program must belong to a branch.')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Go to Branches' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: /^Branches/ }))
    expect(screen.getByRole('button', { name: 'Create branch' })).toBeDisabled()
    await user.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByRole('table')).toHaveTextContent(branch.name)
    expect(screen.getByRole('button', { name: 'Create branch' })).toBeEnabled()
  })

  it('starts in night mode and remembers the cashier’s theme choice', async () => {
    const user = userEvent.setup()
    const firstRender = render(<App />)
    const themeToggle = screen.getByRole('button', { name: 'Night mode' })

    expect(themeToggle).toHaveAttribute('aria-pressed', 'true')
    expect(document.querySelector('.app-shell')).toHaveAttribute('data-theme', 'dark')

    await user.click(themeToggle)
    expect(screen.getByRole('button', { name: 'Night mode' })).toHaveAttribute('aria-pressed', 'false')
    expect(localStorage.getItem('themeMode')).toBe('light')

    firstRender.unmount()
    render(<App />)
    expect(screen.getByRole('button', { name: 'Night mode' })).toHaveAttribute('aria-pressed', 'false')
    expect(document.querySelector('.app-shell')).toHaveAttribute('data-theme', 'light')
  })

  it('validates enrollment selections, previews the discounted fee, and submits the expected enrollment', async () => {
    const user = userEvent.setup()
    render(<App />)

    await user.click(screen.getByRole('button', { name: /Enrollment/ }))
    await user.type(screen.getByLabelText('Student name'), 'Amina Rahman')
    await user.type(screen.getByLabelText('Mobile number'), '01700000000')
    await user.selectOptions(screen.getByLabelText('Program'), program.id)

    // Choosing no course is a business validation rule handled by the form, not the browser.
    await user.click(screen.getByRole('button', { name: 'Create enrollment' }))
    expect(await screen.findByText('Select a program and at least one course.')).toBeInTheDocument()
    expect(api.createStudent).not.toHaveBeenCalled()

    await user.click(screen.getByRole('checkbox', { name: /Backend Basics/ }))
    await user.clear(screen.getByLabelText(/Discount/))
    await user.type(screen.getByLabelText(/Discount/), '10')
    expect(screen.getByText('BDT 9,000')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Create enrollment' }))
    expect(await screen.findByText(`Enrollment saved. Receipt ledger created for ${ledger.name}.`))
      .toBeInTheDocument()
    expect(api.createStudent).toHaveBeenCalledWith({
      branchId: branch.id,
      programId: program.id,
      name: ledger.name,
      mobile: ledger.mobile,
      discountPercent: 10,
      courseIds: ['course-1'],
    })
  })

  it('searches students across branches and opens the chosen ledger', async () => {
    const user = userEvent.setup()
    render(<App />)
    await user.click(screen.getByRole('button', { name: /Students/ }))

    await user.type(screen.getByLabelText(/Search students by name or mobile/), 'Amina')
    await user.click(screen.getByRole('button', { name: 'Search' }))

    expect(await screen.findByText(ledger.name)).toBeInTheDocument()
    await waitFor(() => {
      expect(api.getStudents).toHaveBeenLastCalledWith(
        { page: 1, pageSize: 20, search: 'Amina' },
        expect.any(AbortSignal),
      )
    })

    await user.click(screen.getByRole('button', { name: 'View ledger' }))
    expect(await screen.findByRole('heading', { name: ledger.name })).toBeInTheDocument()
    expect(api.getStudent).toHaveBeenCalledWith(ledger.id, expect.any(AbortSignal))
  })

  it('records and reverses payments for another branch student at the selected cashier branch', async () => {
    const user = userEvent.setup()
    const enrollmentBranch: Branch = {
      id: 'branch-2',
      name: 'Chittagong Branch',
      code: '02',
    }
    const collectedPayment = {
      ...payment,
      branchId: branch.id,
      branchName: branch.name,
    }
    const otherBranchLedger: StudentLedger = {
      ...ledger,
      branchId: enrollmentBranch.id,
      branchName: enrollmentBranch.name,
      payments: [collectedPayment],
    }
    const otherBranchPage: StudentPage = {
      ...studentPage,
      items: [{
        ...studentPage.items[0],
        branchId: enrollmentBranch.id,
        branchName: enrollmentBranch.name,
        paidAmount: ledger.paidAmount,
        dueAmount: ledger.dueAmount,
      }],
    }
    vi.mocked(api.getBranches).mockResolvedValue([branch, enrollmentBranch])
    vi.mocked(api.getStudents).mockResolvedValue(otherBranchPage)
    vi.mocked(api.getStudent).mockResolvedValue(otherBranchLedger)

    render(<App />)
    await user.click(screen.getByRole('button', { name: /Students/ }))
    expect(await screen.findByText(enrollmentBranch.name)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'View ledger' }))
    expect(await screen.findByText(new RegExp(`Enrolled at ${enrollmentBranch.name}`))).toBeInTheDocument()

    await user.type(screen.getByLabelText('Amount (BDT)'), '1000')
    await user.click(screen.getByRole('button', { name: 'Record payment' }))
    await waitFor(() => {
      expect(api.createPayment).toHaveBeenCalledWith(ledger.id, branch.id, 1_000)
    })

    const paymentCard = screen.getByText(payment.receiptNumber).closest<HTMLElement>('article')
    if (!paymentCard) throw new Error('Expected the receipt to be inside a payment card.')
    await user.click(within(paymentCard).getByRole('button', { name: 'Reverse' }))
    await user.type(screen.getByLabelText('Reason for reversal'), 'Processed at cashier branch')
    await user.click(screen.getByRole('button', { name: 'Confirm reversal' }))
    await waitFor(() => {
      expect(api.reversePayment).toHaveBeenCalledWith(
        payment.id,
        branch.id,
        'Processed at cashier branch',
      )
    })
  })

  it('records a payment and completes a reversal with user-visible confirmations', async () => {
    const user = await openStudentLedger()

    await user.type(screen.getByLabelText('Amount (BDT)'), '1000')
    await user.click(screen.getByRole('button', { name: 'Record payment' }))
    expect(await screen.findByText(`Payment received. Receipt ${payment.receiptNumber}.`))
      .toBeInTheDocument()
    expect(api.createPayment).toHaveBeenCalledWith(ledger.id, branch.id, 1_000)

    const paymentCard = screen.getByText(payment.receiptNumber).closest<HTMLElement>('article')
    if (!paymentCard) throw new Error('Expected the receipt to be inside a payment card.')
    await user.click(within(paymentCard).getByRole('button', { name: 'Reverse' }))
    await user.type(screen.getByLabelText('Reason for reversal'), 'Entered in error')
    await user.click(screen.getByRole('button', { name: 'Confirm reversal' }))

    expect(await screen.findByText('Payment reversed. The student’s due has been recalculated.'))
      .toBeInTheDocument()
    expect(api.reversePayment).toHaveBeenCalledWith(payment.id, branch.id, 'Entered in error')
  })

  it('shows server errors when payment and reversal requests fail', async () => {
    const user = await openStudentLedger()
    vi.mocked(api.createPayment).mockRejectedValueOnce(new Error('Payment exceeds the current due.'))

    await user.type(screen.getByLabelText('Amount (BDT)'), '1000')
    await user.click(screen.getByRole('button', { name: 'Record payment' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Payment exceeds the current due.')

    vi.mocked(api.reversePayment).mockRejectedValueOnce(new Error('This payment was already reversed.'))
    const paymentCard = screen.getByText(payment.receiptNumber).closest<HTMLElement>('article')
    if (!paymentCard) throw new Error('Expected the receipt to be inside a payment card.')
    await user.click(within(paymentCard).getByRole('button', { name: 'Reverse' }))
    await user.type(screen.getByLabelText('Reason for reversal'), 'Duplicate request')
    await user.click(screen.getByRole('button', { name: 'Confirm reversal' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('This payment was already reversed.')
  })

  it('runs a report for the chosen date and lets the cashier retry after a server error', async () => {
    const user = userEvent.setup()
    render(<App />)
    await user.click(screen.getByRole('button', { name: /Collections/ }))

    // Wait for the initial report before setting up the failure for the requested date.
    expect(await screen.findByText('BDT 1,250')).toBeInTheDocument()
    vi.mocked(api.getDailyCollection).mockRejectedValueOnce(new Error('Report service unavailable.'))
    const dateInput = screen.getByLabelText('Collection date')

    // jsdom does not implement native date-picker keyboard interactions consistently.
    fireEvent.change(dateInput, { target: { value: '2026-03-15' } })
    await user.click(screen.getByRole('button', { name: 'Run report' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Report service unavailable.')
    expect(api.getDailyCollection).toHaveBeenLastCalledWith(
      branch.id,
      '2026-03-15',
      expect.any(AbortSignal),
    )

    await user.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText('BDT 1,250')).toBeInTheDocument()
    expect(api.getDailyCollection).toHaveBeenLastCalledWith(
      branch.id,
      '2026-03-15',
      expect.any(AbortSignal),
    )
    expect(screen.getByText('Payments received')).toBeInTheDocument()
    expect(screen.getByText('Payments reversed')).toBeInTheDocument()
  })

  it('shows current branch dues grouped by program', async () => {
    const user = userEvent.setup()
    render(<App />)
    await user.click(screen.getByRole('button', { name: /Branch dues/ }))

    expect(await screen.findByRole('heading', { name: 'Outstanding dues by program' })).toBeInTheDocument()
    expect(await screen.findAllByText('BDT 165')).toHaveLength(2)
    expect(screen.getByText('Alpha Program')).toBeInTheDocument()
    expect(screen.getByText('Beta Program')).toBeInTheDocument()
    expect(api.getBranchDueReport).toHaveBeenLastCalledWith(
      branch.id,
      expect.any(AbortSignal),
    )
  })

  it('shows a branch due report error and retries the request', async () => {
    const user = userEvent.setup()
    vi.mocked(api.getBranchDueReport).mockRejectedValueOnce(new Error('Due report unavailable.'))
    render(<App />)
    await user.click(screen.getByRole('button', { name: /Branch dues/ }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Due report unavailable.')
    await user.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findAllByText('BDT 165')).toHaveLength(2)
    expect(api.getBranchDueReport).toHaveBeenCalledTimes(2)
  })
})
