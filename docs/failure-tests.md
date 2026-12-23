# Failure Testing

> Status: scenarios below have not been run yet. Evidence should come from real cluster runs, never fabricated output.

Scenarios to verify:

1. Delete an application pod; observe automatic replacement.
2. Cause a container failure; observe restart behavior.
3. Trigger liveness probe recovery.
4. Trigger readiness failure and verify traffic removal.
5. Perform a rolling update between catalog versions 1.0.0 and 1.1.0.
6. Deploy a faulty Helm release and roll back.
7. Simulate cleanup failure (namespace finalizer), observe retry visibility, then complete cleanup.
8. Verify automatic expiration and deletion.

Each scenario should record the procedure, expected result, actual observation, commands and terminal output.
