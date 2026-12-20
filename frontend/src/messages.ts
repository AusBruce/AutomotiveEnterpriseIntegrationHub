export const errors = {
  auth: ['Authentication required', 'This API requires a delegated AEIH session. Anonymous access is disabled.'],
  denied: ['Access denied', 'Your session does not have permission to read this inventory.'],
  invalid: ['Invalid API response', 'The response did not match the operations v1 contract.'],
  unavailable: ['API unavailable', 'Check that the local Functions host and operations API are running.'],
  input: ['Request rejected', 'The inventory request was not valid.'],
  disabled: ['Local access disabled', 'Operations reads are available only on the local development server.'],
} as const
