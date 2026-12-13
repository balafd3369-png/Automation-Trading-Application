/** Default runtime tuning (overridden per build configuration). */
export const environment = {
  production: false,
  /** Full pressure board poll interval (milliseconds). */
  boardPollMs: 6000,
  /** Option chain REST poll — Dhan batches ~26–34 strikes; avoid 2s hammer. */
  optionChainPollMs: 4000,
  /** Match backend SystemIdentity:RequireAuthentication for hosted friend testing. */
  requireAuth: true,
};
