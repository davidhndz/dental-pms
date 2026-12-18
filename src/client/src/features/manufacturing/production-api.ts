import { z } from 'zod';
import { getJson, post, writeJson } from '../../lib/http';

const taskType = z.enum(['Setup', 'Unload', 'PostProcess']);
const equipment = z.object({
  id: z.string(),
  resourceId: z.string(),
  name: z.string(),
  active: z.boolean(),
});
const setup = z.object({
  printers: z.array(equipment.extend({ compatibilityTags: z.array(z.string()) })),
  stations: z.array(equipment),
  staff: z.array(equipment.omit({ active: true })),
  qualifications: z.array(
    z.object({ staffId: z.string(), taskType, compatibilityTag: z.string() }),
  ),
  hours: z.array(
    z.object({
      resourceId: z.string(),
      dayOfWeek: z.string(),
      localStart: z.string(),
      localEnd: z.string(),
    }),
  ),
  unavailable: z.array(
    z.object({
      id: z.string(),
      resourceId: z.string(),
      startAt: z.string(),
      endAt: z.string(),
      reason: z.string(),
    }),
  ),
  timezone: z.string(),
});
const requirement = z.object({
  id: z.string(),
  treatmentItemId: z.string(),
  version: z.string(),
  deliveryAppointmentId: z.string().nullable(),
  requiredBy: z.string().nullable(),
  inputReadyAt: z.string().nullable(),
  compatibilityTag: z.string(),
});
const treatment = z.object({
  procedureName: z.string(),
  toothNumber: z.number().nullable(),
  patientId: z.string(),
  patientName: z.string(),
});
const job = z.object({
  id: z.string(),
  version: z.string(),
  fabricationRequirementId: z.string(),
  attemptNumber: z.number(),
  status: z.enum([
    'Queued',
    'Scheduled',
    'Setup',
    'Printing',
    'AwaitingUnload',
    'PostProcessing',
    'Ready',
    'Failed',
    'Cancelled',
  ]),
  printerId: z.string().nullable(),
  setupMinutes: z.number(),
  printMinutes: z.number(),
  unloadMinutes: z.number(),
  postProcessMinutes: z.number(),
  plannedStart: z.string().nullable(),
  predictedReadyAt: z.string().nullable(),
  actualSetupAt: z.string().nullable(),
  actualReleaseAt: z.string().nullable(),
  actualReadyAt: z.string().nullable(),
  outcomeReason: z.string().nullable(),
});
const jobRow = z.object({
  job,
  tasks: z.array(
    z.object({
      id: z.string(),
      type: taskType,
      staffId: z.string(),
      stationId: z.string().nullable(),
      status: z.string(),
      plannedStart: z.string(),
      plannedEnd: z.string(),
      actualStart: z.string().nullable(),
      actualEnd: z.string().nullable(),
    }),
  ),
});

export type ProductionSetup = z.infer<typeof setup>;
export type JobRow = z.infer<typeof jobRow>;
export type Requirement = z.infer<typeof requirement>;
export const productionKey = ['production'];

export const loadSetup = (signal: AbortSignal) => getJson('/production/setup', setup, signal);
export const loadJobs = (signal: AbortSignal) =>
  getJson('/production/jobs', z.array(jobRow), signal);
export const loadRequirements = (signal: AbortSignal) =>
  getJson('/production/requirements', z.array(treatment.extend({ requirement })), signal);
export const loadTreatments = (signal: AbortSignal) =>
  getJson('/production/links', z.array(treatment.extend({ id: z.string() })), signal);
export const loadVisits = (id: string, signal: AbortSignal) =>
  getJson(
    `/production/links?treatmentId=${id}`,
    z.array(z.object({ id: z.string(), scheduledStart: z.string() })),
    signal,
  );
export const productionPost = (path: string, body: object) => post(`/production/${path}`, body);
export const productionPut = (path: string, body: object) =>
  writeJson(`/production/${path}`, 'PUT', body, z.unknown());

const timeline = z.object({
  now: z.string(),
  resources: z.array(z.object({ resourceId: z.string(), name: z.string(), kind: z.string() })),
  blocks: z.array(
    z.object({
      resourceId: z.string(),
      jobId: z.string().nullable(),
      kind: z.string(),
      label: z.string(),
      start: z.string(),
      end: z.string(),
    }),
  ),
  milestones: z.array(
    z.object({
      requirementId: z.string(),
      jobId: z.string().nullable(),
      patientId: z.string(),
      visitId: z.string().nullable(),
      visitStart: z.string().nullable(),
      procedureName: z.string(),
      deadline: z.string().nullable(),
      predictedReady: z.string().nullable(),
      actualReady: z.string().nullable(),
      risk: z.string().nullable(),
    }),
  ),
  alerts: z.array(
    z.object({
      id: z.string(),
      fabricationRequirementId: z.string(),
      attemptNumber: z.number(),
      status: z.string(),
      reason: z.string(),
    }),
  ),
});

export function loadTimeline(from: string, to: string, signal: AbortSignal) {
  return getJson(`/production/timeline?${new URLSearchParams({ from, to })}`, timeline, signal);
}

const proposal = z.object({
  id: z.string(),
  expiresAt: z.string(),
  from: z.string(),
  to: z.string(),
  timezone: z.string(),
  result: z.object({
    plans: z.array(
      z.object({
        jobId: z.string(),
        label: z.string(),
        printerName: z.string(),
        setupStaffName: z.string(),
        unloadStaffName: z.string(),
        postProcessStaffName: z.string(),
        stationName: z.string(),
        start: z.string(),
        setupEnd: z.string(),
        printEnd: z.string(),
        unloadStart: z.string(),
        release: z.string(),
        postProcessStart: z.string(),
        ready: z.string(),
        deadline: z.string().nullable(),
        slackMinutes: z.number().nullable(),
        printMinutes: z.number(),
        waitingMinutes: z.number(),
        occupiedMinutes: z.number(),
        comparedCandidates: z.number(),
      }),
    ),
    unresolved: z.array(z.object({ jobId: z.string(), label: z.string(), reason: z.string() })),
  }),
  printers: z.array(
    z.object({
      name: z.string(),
      availableMinutes: z.number(),
      occupiedMinutes: z.number(),
      occupationRatio: z.number().nullable(),
    }),
  ),
});

export const generateProposal = () =>
  writeJson('/production/recommendations', 'POST', {}, proposal);
export const reviewProposal = (id: string, signal: AbortSignal) =>
  getJson(`/production/recommendations/${id}`, proposal, signal);
export const applyProposal = (id: string) => productionPost(`recommendations/${id}/apply`, {});

const stage = z.enum([
  'NeedsOrder',
  'Waiting',
  'Scheduled',
  'Printing',
  'Finishing',
  'Ready',
  'Fitted',
  'Failed',
]);
const boardCase = z.object({
  id: z.string(),
  requirementId: z.string().nullable(),
  requirementVersion: z.string().nullable(),
  inputReady: z.boolean(),
  design: z.enum(['None', 'Designing', 'Review', 'Approved']).optional(),
  patientId: z.string(),
  patientName: z.string(),
  appliance: z.string(),
  toothNumber: z.number().nullable(),
  treatmentStatus: z.string(),
  stage,
  progress: z.number(),
  telemetryPercent: z.number().nullable().optional(),
  resinUsedMl: z.number().nullable().optional(),
  printer: z.string().nullable(),
  plannedStart: z.string().nullable(),
  readyAt: z.string().nullable(),
  neededBy: z.string().nullable(),
  fittingStart: z.string().nullable(),
  fittingId: z.string().nullable(),
  scanName: z.string().nullable(),
  risk: z.string().nullable(),
  attention: z.string().nullable(),
  jobId: z.string().nullable(),
  jobVersion: z.string().nullable(),
  lastMove: z
    .object({ reason: z.string(), fromStart: z.string(), toStart: z.string(), at: z.string() })
    .nullable()
    .optional(),
  attempt: z.number().nullable(),
  problem: z.string().nullable(),
  tag: z.string().nullable(),
  next: z
    .object({
      action: z.string(),
      label: z.string(),
      staffId: z.string().nullable(),
      staffName: z.string().nullable(),
      when: z.string().nullable(),
      dueAt: z.string().nullable().optional(),
      ready: z.boolean(),
      waitingOn: z.string().nullable().optional(),
      until: z.string().nullable().optional(),
    })
    .nullable(),
  steps: z.array(
    z.object({
      type: z.string(),
      staffName: z.string(),
      station: z.string().nullable(),
      start: z.string(),
      end: z.string(),
      status: z.string(),
    }),
  ),
});
const board = z.object({
  now: z.string(),
  utilisation: z.object({ busy: z.number(), total: z.number() }).optional(),
  cases: z.array(boardCase),
  printers: z.array(
    z.object({
      id: z.string(),
      name: z.string(),
      active: z.boolean(),
      state: z.string().optional(),
      holding: z
        .object({
          jobId: z.string(),
          version: z.string(),
          label: z.string(),
          canClear: z.boolean(),
        })
        .nullable()
        .optional(),
      resinName: z.string().nullable().optional(),
      tankMl: z.number().optional(),
      tankCapacityMl: z.number().optional(),
      vatPrints: z.number().optional(),
      vatLifePrints: z.number().optional(),
      lastSeenAt: z.string().nullable().optional(),
      blocks: z.array(
        z.object({
          caseId: z.string(),
          label: z.string(),
          kind: z.string(),
          start: z.string(),
          end: z.string(),
        }),
      ),
    }),
  ),
});

export type BoardCase = z.infer<typeof boardCase>;
export type Board = z.infer<typeof board>;
export type CaseStage = z.infer<typeof stage>;

export async function loadBoard(from: string, to: string, signal: AbortSignal) {
  const result = await getJson(
    `/production/board?${new URLSearchParams({ from, to })}`,
    board,
    signal,
  );
  // "Start setup now" is wrong while the operator is busy; the card says why instead.
  return {
    ...result,
    cases: result.cases.map((item) =>
      item.next && !item.next.ready && item.attention?.includes('Start setup now')
        ? { ...item, attention: null }
        : item,
    ),
  };
}

const materials = z.object({
  today: z.string(),
  resins: z.array(
    z.object({ tag: z.string(), name: z.string(), costPerMl: z.number(), estimate: z.boolean() }),
  ),
  lots: z.array(
    z.object({
      id: z.string(),
      resinTag: z.string(),
      resinName: z.string(),
      lotCode: z.string(),
      volumeMl: z.number(),
      remainingMl: z.number(),
      expiresOn: z.string(),
      daysToExpiry: z.number(),
    }),
  ),
  printers: z.array(
    z.object({
      id: z.string(),
      name: z.string(),
      active: z.boolean(),
      loadedResinTag: z.string().nullable(),
      resinName: z.string().nullable(),
      tankMl: z.number(),
      tankCapacityMl: z.number(),
      tankExpiresOn: z.string().nullable(),
      vatPrintCount: z.number(),
      vatLifePrints: z.number(),
      state: z.string(),
      lastSeenAt: z.string().nullable(),
    }),
  ),
  events: z.array(
    z.object({
      id: z.string(),
      printerId: z.string(),
      printerName: z.string(),
      kind: z.string(),
      severity: z.string(),
      message: z.string(),
      at: z.string(),
    }),
  ),
});
export type Materials = z.infer<typeof materials>;
export const loadMaterials = (signal: AbortSignal) =>
  getJson('/production/materials', materials, signal);

const simulator = z.object({ enabled: z.boolean(), speed: z.number(), paused: z.boolean() });
export type SimulatorState = z.infer<typeof simulator>;
export const loadSimulator = (signal: AbortSignal) => getJson('/demo/simulator', simulator, signal);
export const setSimulator = (body: { speed?: number; paused?: boolean }) =>
  writeJson('/demo/simulator', 'PUT', body, simulator);
export const injectEvent = (kind: string, printerId?: string) =>
  post('/demo/simulator/events', { kind, printerId });

export const decideDesign = (requirementId: string, version: string, approve: boolean) =>
  productionPost(`requirements/${requirementId}/design`, { version, approve });

const costSettings = z.object({
  staffHourly: z.number(),
  equipmentPrice: z.number(),
  purchasedOn: z.string(),
  annualConsumables: z.number(),
  printsPerYear: z.number(),
  protectionPlanAnnual: z.number(),
  vatCost: z.number(),
  vatLifePrints: z.number(),
  shipping: z.number(),
  rushFee: z.number(),
  rushRate: z.number(),
  remakeCost: z.number(),
  remakeRate: z.number(),
});
export type CostSettings = z.infer<typeof costSettings>;

const economics = z.object({
  settings: costSettings,
  period: z.object({ days: z.number() }),
  totals: z.object({
    units: z.number(),
    revenue: z.number(),
    inHouseCost: z.number(),
    labCost: z.number(),
    savings: z.number(),
    margin: z.number(),
    avgCost: z.number(),
    avgLabCost: z.number(),
    reprintRate: z.number(),
    touchMinutesPerUnit: z.number(),
    resinMl: z.number(),
    printerHours: z.number(),
    utilization: z.number(),
  }),
  appliances: z.array(
    z.object({
      name: z.string(),
      units: z.number(),
      revenue: z.number(),
      avgCost: z.number(),
      avgLabCost: z.number(),
      savings: z.number(),
      margin: z.number(),
      resinMl: z.number(),
    }),
  ),
  resins: z.array(z.object({ name: z.string(), ml: z.number(), cost: z.number() })),
  payback: z.object({
    equipmentPrice: z.number(),
    purchasedOn: z.string(),
    savingsToDate: z.number(),
    protectionPlanCosts: z.number(),
    net: z.number(),
    monthlySavings: z.number(),
    monthsToBreakEven: z.number().nullable(),
    series: z.array(z.object({ month: z.string(), cumulative: z.number() })),
  }),
});
export type Economics = z.infer<typeof economics>;
export const loadEconomics = (from: string, to: string, signal: AbortSignal) =>
  getJson(`/production/economics?${new URLSearchParams({ from, to })}`, economics, signal);
export const saveCostSettings = (body: CostSettings) =>
  writeJson('/production/economics/settings', 'PUT', body, z.unknown());

const replanResult = z.object({ applied: z.boolean(), message: z.string() });
/** Plans every waiting and not-yet-started job again from now, most urgent delivery first. */
export const replanNow = () =>
  post('/production/replan', {}).then((value) => replanResult.parse(value));
