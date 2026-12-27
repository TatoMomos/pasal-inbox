import { HttpResourceRef } from '@angular/common/http';
import { computed, effect, signal, untracked } from '@angular/core';

/** The value a resource last loaded, or undefined when it has none. */
export function lastValue<T>(resource: HttpResourceRef<T | undefined>) {
  return computed(() => (resource.hasValue() ? resource.value() : undefined));
}

/** `reload()` does nothing while a request is running, so remember to reload once it finishes. */
export function refresher(resource: HttpResourceRef<unknown>): () => void {
  const requested = signal(false);
  effect(() => {
    if (requested() && !resource.isLoading()) {
      untracked(() => {
        requested.set(false);
        resource.reload();
      });
    }
  });
  return () => requested.set(true);
}
