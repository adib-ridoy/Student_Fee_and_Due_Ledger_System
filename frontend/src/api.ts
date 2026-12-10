// Keep local development same-origin via Vite's proxy; deployments can set a separate API origin.
const configuredApiUrl = import.meta.env.VITE_API_BASE_URL ?? ''
const apiBaseUrl = configuredApiUrl.replace(/\/+$/, '')

// These interfaces mirror the API's camel-case JSON contracts used by the cashier screens.
export interface Branch {
  id: string
  name: string
  code: string
}

export interface Course {
  id: string
  trainingProgramId: string
  name: string
  currentFee: number
}

export interface Program {
  id: string
  branchId: string
  branchName: string
  name: string
  courses: Course[]
}

export interface StudentListItem {
  id: string
  branchId: string
  branchName: string
  programId: string
  programName: string
  name: string
  mobile: string
  discountPercent: number
  payableAmount: number
  paidAmount: number
  dueAmount: number
}

export interface StudentPage {
  items: StudentListItem[]
  page: number
  pageSize: number
  totalCount: number
}

export interface StudentCourse {
  courseId: string
  courseName: string
  feeAtEnrollment: number
}

export interface StudentPayment {
  id: string
  branchId: string
  branchName: string
  amount: number
  receiptNumber: string
  receivedAtUtc: string
  reversalBranchId: string | null
  reversalBranchName: string | null
  reversedAtUtc: string | null
  reversalReason: string | null
}

export interface StudentLedger {
  id: string
  branchId: string
  branchName: string
  programId: string
  name: string
  mobile: string
  discountPercent: number
  totalFeeAtEnrollment: number
  discountAmount: number
  payableAmount: number
  paidAmount: number
  dueAmount: number
  courses: StudentCourse[]
  payments: StudentPayment[]
}

export interface Payment {
  id: string
  studentId: string
  branchId: string
  branchName: string
  amount: number
  receiptNumber: string
  receivedAtUtc: string
  reversalBranchId: string | null
  reversalBranchName: string | null
  reversedAtUtc: string | null
  reversalReason: string | null
}

export interface CollectionPayment {
  paymentId: string
  receiptNumber: string
  amount: number
  receivedAtUtc: string
}

export interface CollectionReversal {
  paymentId: string
  receiptNumber: string
  amount: number
  reversedAtUtc: string
  reason: string
}

export interface DailyCollection {
  branchId: string
  branchName: string
  date: string
  timeZone: string
  grossReceivedAmount: number
  reversedAmount: number
  netCollectionAmount: number
  paymentCount: number
  reversalCount: number
  payments: CollectionPayment[]
  reversalEvents: CollectionReversal[]
}

export interface ProgramDueSummary {
  programId: string
  programName: string
  studentCount: number
  totalDue: number
}

export interface BranchDueReport {
  branchId: string
  branchName: string
  studentCount: number
  totalDue: number
  programs: ProgramDueSummary[]
}

export interface CreateStudentPayload {
  branchId: string
  programId: string
  name: string
  mobile: string
  discountPercent: number
  courseIds: string[]
}

// Retain the HTTP status so callers and diagnostics can distinguish server responses from network failures.
export class ApiError extends Error {
  public readonly status: number

  constructor(
    message: string,
    status: number,
  ) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

function problemMessage(payload: unknown, status: number): string {
  // ASP.NET Problem Details can contain a general detail, field errors, or a title.
  if (typeof payload === 'object' && payload !== null) {
    const problem = payload as {
      detail?: unknown
      title?: unknown
      errors?: unknown
    }

    if (typeof problem.detail === 'string' && problem.detail.trim()) {
      return problem.detail
    }

    if (typeof problem.errors === 'object' && problem.errors !== null) {
      const fieldMessages = Object.values(problem.errors as Record<string, unknown>)
        .flatMap((value) => Array.isArray(value) ? value : [])
        .filter((value): value is string => typeof value === 'string')
      if (fieldMessages.length > 0) return fieldMessages.join(' ')
    }

    if (typeof problem.title === 'string' && problem.title.trim()) {
      return problem.title
    }
  }

  return `The request failed (HTTP ${status}). Please try again.`
}

async function request<T>(
  path: string,
  init: RequestInit = {},
): Promise<T> {
  // Accept Problem Details so validation and business-rule failures can be shown to the user.
  const headers = new Headers(init.headers)
  headers.set('Accept', 'application/json, application/problem+json')
  if (init.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json')
  }

  let response: Response
  try {
    response = await fetch(`${apiBaseUrl}${path}`, { ...init, headers })
  } catch (error) {
    // Let callers ignore cancelled requests; translate real network failures into a displayable error.
    if (error instanceof DOMException && error.name === 'AbortError') throw error
    throw new ApiError(
      'Could not connect to the ledger API. Check that the backend is running and try again.',
      0,
    )
  }

  // Read once as text because error responses may be empty or non-JSON.
  const rawBody = await response.text()
  let payload: unknown = null
  if (rawBody) {
    try {
      payload = JSON.parse(rawBody) as unknown
    } catch {
      payload = null
    }
  }

  if (!response.ok) {
    throw new ApiError(problemMessage(payload, response.status), response.status)
  }

  if (payload === null) {
    throw new ApiError('The server returned an empty response. Please try again.', response.status)
  }

  return payload as T
}

function jsonBody(value: unknown): string {
  return JSON.stringify(value)
}

// One typed API entry point keeps URL construction, payloads, and response types consistent.
export const api = {
  getBranches: (signal?: AbortSignal) =>
    request<Branch[]>('/branches', { signal }),

  createBranch: (name: string) =>
    request<Branch>('/branches', {
      method: 'POST',
      body: jsonBody({ name }),
    }),

  getPrograms: (signal?: AbortSignal) =>
    request<Program[]>('/programs', { signal }),

  createProgram: (payload: {
    branchId: string
    name: string
    courses: { name: string; currentFee: number }[]
  }) =>
    request<Program>('/programs', {
      method: 'POST',
      body: jsonBody(payload),
    }),

  updateCourseFee: (courseId: string, currentFee: number) =>
    request<Course>(`/courses/${encodeURIComponent(courseId)}`, {
      method: 'PATCH',
      body: jsonBody({ currentFee }),
    }),

  getStudents: (
    query: {
      page: number
      pageSize: number
      branchId?: string
      search: string
    },
    signal?: AbortSignal,
  ) => {
    // The cashier register searches all enrollment branches unless a branch filter is requested.
    const parameters = new URLSearchParams({
      page: String(query.page),
      pageSize: String(query.pageSize),
    })
    if (query.branchId) parameters.set('branchId', query.branchId)
    if (query.search) parameters.set('search', query.search)
    return request<StudentPage>(`/students?${parameters.toString()}`, { signal })
  },

  createStudent: (payload: CreateStudentPayload) =>
    request<StudentLedger>('/students', {
      method: 'POST',
      body: jsonBody(payload),
    }),

  getStudent: (studentId: string, signal?: AbortSignal) =>
    request<StudentLedger>(`/students/${encodeURIComponent(studentId)}`, { signal }),

  createPayment: (studentId: string, branchId: string, amount: number) =>
    request<Payment>(`/students/${encodeURIComponent(studentId)}/payments`, {
      method: 'POST',
      body: jsonBody({ branchId, amount }),
    }),

  reversePayment: (paymentId: string, branchId: string, reason: string) =>
    request<Payment>(`/payments/${encodeURIComponent(paymentId)}/reversal`, {
      method: 'POST',
      body: jsonBody({ branchId, reason }),
    }),

  getDailyCollection: (
    branchId: string,
    date: string,
    signal?: AbortSignal,
  ) => {
    // URLSearchParams safely encodes the date query; the branch remains part of the route.
    const parameters = new URLSearchParams({ date })
    return request<DailyCollection>(
      `/branches/${encodeURIComponent(branchId)}/collections?${parameters.toString()}`,
      { signal },
    )
  },

  getBranchDueReport: (branchId: string, signal?: AbortSignal) =>
    request<BranchDueReport>(
      `/branches/${encodeURIComponent(branchId)}/due-report`,
      { signal },
    ),
}
