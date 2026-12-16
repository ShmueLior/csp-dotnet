---
applicability_contexts:
  - "Transient failures in HTTP clients"
csp_spec: "0.19.0"
description: "Bound retries with exponential backoff."
id: "craft_1j9evw7s108eqsv26dtghb6qm7"
kinds:
  - "procedure"
name: "retry-helper"
provenance:
  -
    action: "created"
    at: "2026-09-01T09:00:00.000Z"
    by: "github.com/alice"
    environment:
      csp.client.name: "sdk"
      csp.client.version: "0.1.0"
tags:
  - "reliability"
  - "http"
---
Retry at most three times.
