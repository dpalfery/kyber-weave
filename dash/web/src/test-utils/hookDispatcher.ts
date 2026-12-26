import * as React from 'react'

let hookStates: unknown[] = []
let hookIndex = 0

/** Lets a test call a component as a plain function, outside a React render. */
export function installHookDispatcher(): void {
  const reactInternals = (
    React as unknown as {
      __CLIENT_INTERNALS_DO_NOT_USE_OR_WARN_USERS_THEY_CANNOT_UPGRADE?: {
        H?: unknown
      }
    }
  ).__CLIENT_INTERNALS_DO_NOT_USE_OR_WARN_USERS_THEY_CANNOT_UPGRADE

  if (!reactInternals) return
  reactInternals.H = {
    useState: <T>(v: T | (() => T)): [T, (val: T | ((prev: T) => T)) => void] => {
      const idx = hookIndex++
      if (idx >= hookStates.length) {
        hookStates.push(typeof v === 'function' ? (v as () => T)() : v)
      }
      const setter = (next: T | ((prev: T) => T)) => {
        hookStates[idx] = typeof next === 'function' ? (next as (prev: T) => T)(hookStates[idx] as T) : next
      }
      return [hookStates[idx] as T, setter]
    },
    useMemo: <T>(fn: () => T) => fn(),
    useCallback: <T>(fn: T) => fn,
    useRef: <T>(v: T) => ({ current: v }),
    useEffect: () => {},
    useLayoutEffect: () => {},
    useId: () => 'test-id',
  }
}

/** Forgets all hook state. */
export function clearHooks(): void {
  hookStates = []
  hookIndex = 0
}

/** Starts the next component call at its first hook, keeping the stored state. */
export function rewindHooks(): void {
  hookIndex = 0
}
