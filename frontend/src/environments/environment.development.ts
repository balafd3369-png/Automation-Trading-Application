export const environment = {
  production: false,
  /** 1s board poll caused main-thread lag; 4s keeps rails fresh without hammering API/UI. */
  boardPollMs: 4000,
  optionChainPollMs: 2000,
  /** true = login required (recommended for m.Stock OTP / 1D.1). false = legacy anonymous local API. */
  requireAuth: true,
};
