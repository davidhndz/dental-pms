import { useQuery } from '@tanstack/react-query';
import { lazy, Suspense } from 'react';
import { Navigate, Route, Routes } from 'react-router';
import { LoginPage } from '../features/auth/LoginPage';
import { loadSession, STAFF_SESSION_KEY } from '../features/auth/staff-session';
import { PatientForm } from '../features/patients/PatientForm';
import { PatientListPage } from '../features/patients/PatientListPage';
import { SettingsPage } from '../features/practice/SettingsPage';
import { StaffShell } from './StaffShell';

const SchedulePage = lazy(() =>
  import('../features/scheduling/SchedulePage').then((module) => ({
    default: module.SchedulePage,
  })),
);
const PatientProfilePage = lazy(() =>
  import('../features/patients/PatientProfilePage').then((module) => ({
    default: module.PatientProfilePage,
  })),
);

const CheckoutPage = lazy(() =>
  import('../features/billing/CheckoutPage').then((module) => ({ default: module.CheckoutPage })),
);
const VisitPage = lazy(() =>
  import('../features/intake/VisitPage').then((module) => ({ default: module.VisitPage })),
);
const PayPage = lazy(() =>
  import('../features/payments/PayPage').then((module) => ({ default: module.PayPage })),
);
const BillingPage = lazy(() =>
  import('../features/billing/BillingPage').then((module) => ({ default: module.BillingPage })),
);
const ScanInboxPage = lazy(() =>
  import('../features/scan-inbox/ScanInboxPage').then((module) => ({
    default: module.ScanInboxPage,
  })),
);
const MessagesPage = lazy(() =>
  import('../features/messaging/MessagesPage').then((module) => ({ default: module.MessagesPage })),
);
const MyDayPage = lazy(() =>
  import('../features/workday/MyDayPage').then((module) => ({ default: module.MyDayPage })),
);
const AuditPage = lazy(() =>
  import('../features/audit/AuditPage').then((module) => ({ default: module.AuditPage })),
);
const AccountPage = lazy(() =>
  import('../features/auth/AccountPage').then((module) => ({ default: module.AccountPage })),
);
const StatementPage = lazy(() =>
  import('../features/billing/StatementPage').then((module) => ({ default: module.StatementPage })),
);
const PatientPresentationPage = lazy(() =>
  import('../features/presentation/PatientPresentation').then((module) => ({
    default: module.PatientPresentationPage,
  })),
);

const ProductionPage = lazy(() =>
  import('../features/manufacturing/ProductionPage').then((module) => ({
    default: module.ProductionPage,
  })),
);

export function App() {
  // The patient's visit page works without a staff session, so it never waits for one.
  const publicPage = ['/visit/', '/pay/'].some((prefix) =>
    window.location.pathname.startsWith(prefix),
  );
  const session = useQuery({
    queryKey: STAFF_SESSION_KEY,
    queryFn: ({ signal }) => loadSession(signal),
    retry: false,
    enabled: !publicPage,
  });

  if (publicPage)
    return (
      <Suspense fallback={<main className="visit-page">Loading…</main>}>
        <Routes>
          <Route path="/visit/:token" element={<VisitPage />} />
          <Route path="/pay/:token" element={<PayPage />} />
        </Routes>
      </Suspense>
    );

  if (session.isPending)
    return (
      <main className="workspace-content" role="status">
        Checking staff session…
      </main>
    );
  if (session.isError)
    return (
      <main className="workspace-content">
        <p className="error" role="alert">
          Unable to check your session.
        </p>
        <button className="secondary-button" onClick={() => void session.refetch()}>
          Try again
        </button>
      </main>
    );

  return (
    <Suspense
      fallback={
        <main className="workspace-content" role="status">
          Loading workspace…
        </main>
      }
    >
      <Routes>
        <Route
          path="/login"
          element={session.data ? <Navigate to="/today" replace /> : <LoginPage />}
        />
        <Route
          element={
            session.data ? <StaffShell session={session.data} /> : <Navigate to="/login" replace />
          }
        >
          <Route index element={<Navigate to="/today" replace />} />
          <Route path="today" element={<MyDayPage />} />
          <Route path="my-day" element={<Navigate to="/today" replace />} />
          <Route path="dashboard" element={<Navigate to="/today" replace />} />
          <Route path="messages" element={<MessagesPage />} />
          <Route path="scan-inbox" element={<ScanInboxPage />} />
          <Route path="billing" element={<BillingPage />} />
          <Route path="claims" element={<Navigate to="/billing" replace />} />
          <Route path="patients" element={<PatientListPage />} />
          <Route path="patients/new" element={<PatientForm />} />
          <Route path="patients/:id" element={<PatientProfilePage />} />
          <Route path="patients/:id/edit" element={<PatientProfilePage edit />} />
          <Route path="schedule" element={<SchedulePage />} />
          <Route path="treatments" element={<Navigate to="/schedule?panel=treatment" replace />} />
          <Route path="recall" element={<Navigate to="/schedule?panel=recall" replace />} />
          <Route path="audit" element={<AuditPage />} />
          <Route path="account" element={<AccountPage />} />
          <Route path="appointments/:id/checkout" element={<CheckoutPage />} />
          {session.data && (
            <Route path="production" element={<ProductionPage session={session.data} />} />
          )}
          <Route
            path="settings"
            element={
              session.data?.permissions.includes('ManagePractice') ? (
                <SettingsPage />
              ) : (
                <Navigate to="/patients" replace />
              )
            }
          />
        </Route>
        <Route
          path="/patients/:id/statement"
          element={session.data ? <StatementPage /> : <Navigate to="/login" replace />}
        />
        <Route
          path="/patients/:id/present/:presentationId"
          element={session.data ? <PatientPresentationPage /> : <Navigate to="/login" replace />}
        />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </Suspense>
  );
}
