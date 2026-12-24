# ADR-0029: A module records the samples it removed

**Status:** Accepted (owner, 2026-12-24, on #927).
**Date:** 2026-12-24

## Context

A module starts with code that is only there to be copied: the general sample (`Sample`, #734) and, with a model
provider, the use case `AskTheModel`. AGENTS.md told a project to delete them by hand once it had code of its own. The
generator did not know that it had: every upgrade regenerates the whole project from `fabric.yaml`, so each change to a
sample's template came back as a conflict per deleted file, "deleted by the project, changed by fabric", in every module
and every upgrade, and a new file of the sample came back without one.

The owner chose, on #927, to record the removal in `fabric.yaml`, per module, with a command that removes a sample and
writes the entry, for both samples. A record without an entry generates what it did before.

## Decision

1. **`fabric.yaml` records it under the module**, after its choices, in the order the samples were removed:

   ```yaml
   modules:
     billing:
       module.style: ddd
       removed-samples: [module-sample, ask-the-model]
   ```

   The key is written only when a sample was removed. It names what the project does not have, not a choice, so it is not
   a dimension: `--set` cannot set it, and every new module starts with its samples. A name no pack has, an empty list
   and a name given twice are errors.

2. **A pack says which files are a sample's**: `sample: <name>` on a per-module file entry (`docs/packs.md`). Composition
   leaves such a file out for a module that removed the sample. A file that stays and refers to the sample, such as the
   module's page or the copy of the OpenAPI document, branches on `module.removed_samples` at generation time (ADR-0001);
   nothing in a generated project knows of the entry.

3. **`fabric remove-sample <module> <sample>`** writes the project from its record and from the record with the entry, and
   merges the second into the project with the first as the merge base, as `fabric change` does (ADR-0016 C3), with the same
   conditions: a clean working tree, and a project this fabric and catalog wrote. Nothing is committed. A sample file the
   project edited is left as a conflict with its content in place. Files already deleted or renamed by hand are no
   conflict, so the command also records a removal that already happened.

4. **The sample's migration** is deleted with it, since a project usually removes the sample before anything is deployed.
   It stays where deleting it would do harm: when the module has migrations of its own, which build on it, and with
   `--keep-migration`, for a database that has the table. The project then adds the migration that drops the table, and the
   summary says so. A pack marks these files `sample-migration: true`. A kept migration is the project's own from then on:
   no upgrade changes or deletes it.

5. **An upgrade writes its merge base with the same command.** After the `new` and `add-module` calls of ADR-0016 E4, the
   recorded generator runs `remove-sample` for each entry. A project that has an entry was written by a fabric that knows
   the command, as with `--namespace`.

## Consequences

- An upgrade neither conflicts on a removed sample nor brings it or a new file of it back.
- A project deletes a sample with the command, not by hand; AGENTS.md says so. One that already deleted it by hand
  upgrades to a fabric with the command first, then runs it once per module and sample.
- The names `module-sample` and `ask-the-model` are part of the format of `fabric.yaml` and stay as they are.
- There is no command that brings a sample back; `git revert` of the removal does. Deleting the entry alone does not.
- The evals' use case `ask-the-model` stands for a module's own and refers to no module's code, so it stays.
- Screenshots a project committed of a removed sample's page are its own files and are left for it to delete.
- `tests/Integration.Tests`' document test and the generated client follow the sample out of `web/app/openapi.json`; the
  summary asks for the integration tests and `pnpm codegen` as after any change under `src/`.
