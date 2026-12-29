import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Bell } from 'lucide-react';
import { DateTime } from 'luxon';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useClickAway } from '../lib/use-click-away';
import { useNavigate } from 'react-router';
import { z } from 'zod';
import { getJson, post } from '../lib/http';

const notifications = z.object({
  unread: z.number(),
  items: z.array(
    z.object({
      id: z.string(),
      kind: z.string(),
      title: z.string(),
      body: z.string(),
      link: z.string().nullable(),
      createdAt: z.string(),
      read: z.boolean(),
    }),
  ),
});
const KEY = ['notifications'];

/** The bell: unread count, the latest items, and a short pop-up when something new arrives. */
export function NotificationBell() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const [open, setOpen] = useState(false);
  const [toast, setToast] = useState<string | null>(null);
  const seen = useRef<string | null | undefined>(undefined);
  const { data } = useQuery({
    queryKey: KEY,
    queryFn: ({ signal }) => getJson('/notifications', notifications, signal),
    refetchInterval: 10_000,
  });
  const markRead = useMutation({
    mutationFn: (id: string) => post(`/notifications/${id}/read`),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: KEY }),
  });
  const markAll = useMutation({
    mutationFn: () => post('/notifications/read-all'),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: KEY }),
  });

  const newest = data?.items[0];
  useEffect(() => {
    if (!data) {
      return;
    }

    // The first load only records what is already there. Later arrivals pop up.
    if (seen.current !== undefined && newest && newest.id !== seen.current && !newest.read) {
      setToast(`${newest.title}: ${newest.body}`);
    }

    seen.current = newest?.id ?? null;
  }, [data, newest]);
  useEffect(() => {
    if (!toast) {
      return;
    }

    const timer = window.setTimeout(() => setToast(null), 6000);
    return () => window.clearTimeout(timer);
  }, [toast]);

  const unread = data?.unread ?? 0;
  const box = useRef<HTMLDivElement>(null);
  const close = useCallback(() => setOpen(false), []);
  useClickAway(box, open, close);
  return (
    <div className="notification-bell" ref={box}>
      <button
        className="secondary-button bell-button"
        type="button"
        aria-label={unread ? `Notifications, ${unread} unread` : 'Notifications'}
        aria-expanded={open}
        onClick={() => setOpen((value) => !value)}
      >
        <Bell size={16} aria-hidden="true" />
        {unread > 0 && <span className="bell-count">{unread > 99 ? '99+' : unread}</span>}
      </button>
      {open && (
        <div className="bell-panel" role="region" aria-label="Notifications">
          <div className="section-heading">
            <strong>Notifications</strong>
            <button
              className="text-button"
              type="button"
              disabled={unread === 0}
              onClick={() => markAll.mutate()}
            >
              Mark all read
            </button>
          </div>
          {data?.items.length === 0 && <p className="muted">You are all caught up.</p>}
          <ul>
            {data?.items.map((item) => (
              <li key={item.id} className={item.read ? 'read' : 'unread'}>
                <button
                  type="button"
                  onClick={() => {
                    if (!item.read) {
                      markRead.mutate(item.id);
                    }

                    setOpen(false);
                    if (item.link) {
                      void navigate(item.link);
                    }
                  }}
                >
                  <strong>{item.title}</strong>
                  <span>{item.body}</span>
                  <span className="muted">
                    {DateTime.fromISO(item.createdAt).toRelative() ?? ''}
                  </span>
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
      {toast && (
        <div className="bell-toast" role="status">
          {toast}
        </div>
      )}
    </div>
  );
}
