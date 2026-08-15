declare const __FILE_SYNC_BUILD_ID__: string
declare const __FILE_SYNC_BUILD_TIMESTAMP_UTC__: string

// These values are replaced by Vite while it builds the bundle. They deliberately
// do not use the browser clock, so a screenshot or support report identifies the
// exact client build that was loaded.
export const buildInfo = {
  id: __FILE_SYNC_BUILD_ID__,
  timestampUtc: __FILE_SYNC_BUILD_TIMESTAMP_UTC__,
} as const
