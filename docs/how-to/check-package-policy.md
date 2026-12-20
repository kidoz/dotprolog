# Check package vulnerabilities and licenses

Use [Propack 0.18.0](manage-packages.md#install-propack-0180) for these commands.
Standalone 0.17.2 ignores the policy file. For compilation and
`dotnet prolog package check`, use a DotProlog toolchain with policy support, such as 0.20.0.

`propack.policy.json` is the base for both checks. It sits beside the lock, and schema 1 manifests
stay unchanged. The lock still proves the bytes. The policy decides which of those bytes are
acceptable.

Put the file in the project root. When it is absent, restore and compilation behave as before.
When it is present, `restore`, `update`, `check`, `tree`, `run`, and compilation all apply it
after the tree hash matches. A failure leaves the existing lock in place and does not write a new one.

## Try a policy in a disposable project

Run these commands in a new, empty directory. They create a project at version
`0.1.0` and lock it before any policy is present.

```sh
propack init demo/app
propack update
```

Save the following as `UPSTREAM.json` in the same directory. This license applies
only to the example. For a real package, record its actual license.

```json
{ "license": "MIT" }
```

Save this policy as `propack.policy.json`. The advisory is fictional.

```json
{
  "schema": 1,
  "licenses": ["MIT"],
  "advisories": [
    {
      "id": "EXAMPLE-001",
      "package": "demo/app",
      "versions": ">=0.1.0 <0.1.1",
      "summary": "Demonstration only."
    }
  ]
}
```

Run `propack check`. It should fail with `Advisory EXAMPLE-001 matches demo/app 0.1.0`.
The policy also checks the root package, so this example needs no dependencies.

To simulate a fixed release, change the version in the demo's `propack.json` to
`0.1.1`, then refresh the lock and check again.

```sh
propack update
propack check
```

Expect `Vulnerability and license policy verified.` With the
[DotProlog CLI](../index.md#run-a-single-file) installed, `dotnet prolog package check`
in the same directory reports the same result.

The [format reference](../reference/propack-format.md) is the field contract. Unknown fields are rejected.

## Vulnerabilities

An advisory matches a locked package by name plus every version, version range and tree hash you
supply. At least one of those is required. `version` names one exact release. `versions` names a range
and is written as comparators separated by spaces, such as `<1.4.2` or `>=1.0.0 <1.4.2`; a version is in
the range when every comparator holds. A range that does not parse is rejected like any other invalid
advisory field. `versions` is newer than the first stable release, so a propack version that predates it
rejects a policy file that uses the field. `advisoryFiles` points at extra
`{ "schema": 1, "advisories": [] }` files
inside the project, so a feed can be vendored without mixing it into the allow list. `ignore`
accepts an id only when that id is actually loaded. There is no network feed: the committed files
are the whole database. The root application is included.

## Licenses

Omit `licenses` and this filter stays off. Set it, and every package, including the root, must
declare `license` in `UPSTREAM.json`. `LICENSE.txt` is not parsed. The value is an SPDX expression:
`AND` requires both sides, `OR` requires one, and `Apache-2.0 WITH LLVM-exception` is a single
allow-list entry.

## Check the repository sample

From the repository root, [restore the portable sample](manage-packages.md#run-the-portable-example)
and run either check. This sample has no policy file, so both commands report that
no policy was applied.

```sh
propack check --project samples/PortablePackages/app
dotnet prolog package check --project samples/PortablePackages/app
```

Restore, update, and compilation run the same filters whenever the policy file is present.
