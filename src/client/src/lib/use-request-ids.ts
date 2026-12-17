import { useRef } from 'react';

export function useRequestIds() {
  const requests = useRef(new Map<string, string>());

  return {
    idFor(payload: object) {
      const key = JSON.stringify(payload);
      const existing = requests.current.get(key);
      if (existing) return existing;

      const id = crypto.randomUUID();
      requests.current.set(key, id);
      return id;
    },
  };
}
