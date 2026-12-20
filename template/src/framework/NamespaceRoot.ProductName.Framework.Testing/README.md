# Framework.Testing

The portable part of the testing system (ADR-005): the test execution contexts, the domain event
test wiring, stubs for the ports that leave a service, and the code rules.

- `TestExecutionContext` and its ladder (`ServiceTestExecutionContext`, `DbTestExecutionContext`,
  `ServiceDbTestExecutionContext`, `InMemoryTestExecutionContext`): a real DI container per test, a
  database per test, arrange/act/assert in separate scopes, mocks that survive scopes. `ActAsync`
  of the service-and-database contexts publishes its scope to the domain event interceptors, so the
  pre-save and post-commit handlers run as in the service.
- `DomainEventsTestExtensions.AddDomainEvents`: registers the dispatcher and an explicit handler
  set for a test. It wires the EF pipeline from `Framework.DomainEvents`
  (`AddDomainEventCore` / `AddDomainEventPersistence`).
- `Rules`: `TokensInResponses`, a rule check over controllers.
- `TestSkip`, `TestHelpers`, `TestDomainExecutionContext`: the small helpers every test project
  sets up or reaches for.

- `PostgresDbTestExecutionContext` / `SqlServerDbTestExecutionContext` with `Integration/Postgres`
  and `Integration/SqlServer` — the real-database test servers, and `TestDatabase.UseSolutionDatabase`
  that points a context at the database of the test. They are tied to the database provider module the
  solution was generated with, so this project references it conditionally.

What stays in `NamespaceRoot.ProductName.Common.Testing`, because it is tied to the solution rather
than to the way of testing:

- `TestCategories` and the `global using Shouldly` a test project takes from there.

The audit verifiers (`AuditMarkerVerifier`, `AuditRedactionVerifier`, `SetBasedWriteVerifier`) moved
to `NamespaceRoot.ProductName.Framework.Audit`, which a service takes with `--Audit`: they hold an
entity to the markers of the journal, so they belong with the journal.

No test framework here: a test project adds its own and tells `TestSkip` how it skips a test, from
its `TestFramework.cs`. It carries no `.Tests` project of its own because it is a test harness,
exercised by the test projects that build on it (`Common.Tests`, `Framework.DomainEvents.Tests`,
and the service tests).
