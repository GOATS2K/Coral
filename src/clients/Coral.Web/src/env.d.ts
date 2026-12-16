/** The dev proxy's target (vite.config.ts), for the development-build note shown when the server can't be reached. */
declare const __CORAL_API__: string
/** This build's version, commit and commit date (vite.config.ts); the dev server's /__coral/build is newer. */
declare const __CORAL_BUILD__: { version: string; commit?: string; date?: string }
