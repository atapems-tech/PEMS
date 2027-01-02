# PEMS vendor tool (licences, versions)

Plan rows #106 and #341, design: [LICENSING_TECHNICAL_DESIGN.md](../../docs/design/LICENSING_TECHNICAL_DESIGN.md) section 9.
A separate web app that runs **only on an owner computer** (Hamid's or Saber's own), on the loopback address. It is never part of a customer package and never runs on a server or CI.

## Run

```bash
cp tools/PemsVendorTool/vendor.env.example vendor.env      # edit DataDirectory and OperatorName
VENDOR_ENV_FILE=./vendor.env dotnet run --project tools/PemsVendorTool
# open http://127.0.0.1:5290
```

Two flags keep it out of customer builds: the `PEMS_VENDOR_TOOL` compile constant (set only in this project) and `VendorTool__Mode=true` at run time. `PEMS.Tests` fails if `PEMS.Web` or any product project references this tool.

## Sign a release or a package

The list of a release (`tools/release/Release.ps1`) and of a package from the panel of the product is signed here, never there:

```bash
VendorTool__Mode=true dotnet run --project tools/PemsVendorTool -- sign <release folder or package.unsigned.zip> --key <key file>
```

The passphrase is asked. Every file is compared with the list first; a folder or package that is not complete is not signed. The product accepts only keys of
`PEMS.Licensing/Crypto/trusted-update-keys.json`; a licence key signs no version and no package.

The page **Versions** signs the same way when it takes a release in, so the command is needed only for packages and for a release signed on another computer.

## Library of versions

`VendorTool__LibraryDirectory` (without a value `library` below the data folder) keeps every version for good:

```text
files/<sha256>         a file of a program, once however many versions have it
versions/<version>/    pems-list.json (signed), changes.md, symbols/, PEMS-Setup-<version>.exe
```

1. Build the version: `tools/release/Release.ps1 -Version <version>`, from its tag. A trial without a tag is not taken in.
2. Page **Versions**: give the release folder, the file of the update key and its passphrase. The list is signed and the version taken in, once.
3. Build the installer, which carries the signed list: `tools/release/Release.ps1 -Version <version> -SetupOnly`, and add it on the page.
4. Bring the second copy up to date (`VendorTool__LibraryCopyDirectory`, best on another disk). It gets the ledger too, and no key.

**Check the library** reads every file again. **Take out** writes a version into an empty folder, byte by byte as it was released. A file the check names in the
second copy is deleted there by hand and copied again.

## An update file for a client

Page **Updates**: the installation (its version is known from the page Clients), the version it goes to, the update key. `pems-<from>-<to>.pemsupdate` is downloaded:
the signed list of the target and only the files that are new or changed. Nothing is built, and the same choice gives the same bytes. The client uploads it in PEMS.

## Pages (every vendor step is a UI step, rule 20)

| Page | Does |
|---|---|
| Customers | the register of the clients; the page Issue adds a new one by its name |
| Keys | generate a licence key (stored encrypted, passphrase typed per session, never exported); make the update key in a folder you name; show the public lines for `trusted-keys.json` and `trusted-update-keys.json` |
| Issue | paste the key of an installation (or upload its `.pemsreq`), look at the checks, choose client, server and licence, and download one file. A key that has its licence gets the same file again. A test installation of a client is a choice on the page and counts as no transfer |
| Ledger | list and filter issued licences, download, change customer or note, revoke, export CSV and Excel |
| Import | add licences issued before the ledger existed, one file or a zip of them (each signature must verify) |
| Versions | take in a release and sign it, add its installer, see date, parts and changes, check all files, copy, take a version out |
| Updates | choose an installation and the version it goes to, see what it brings, sign and download the one update file; it is entered as a delivery |
| Packages | sign a package of single modules or rows for an installation it fits; the client runs it in PEMS without a new program; it is entered as a delivery |
| Clients | what runs at each site of a client (version, modules, install id) and which file a client got: date, way, checksum and result |
| Reports | take in the `.pemsreport` a client downloads on its page *Versions and updates*: it enters version and modules on Clients and the result of each delivered file; a changed report is refused |
| Audit | hash-chained audit log and its integrity check |

Data lives in `VendorTool__DataDirectory`: `ledger.sqlite` and `keys/vendor-key-<id>.json` (encrypted). Back both up as the key procedure (plan row #107, `docs/process/KEY_MANAGEMENT.md`) says; never commit them (`vendor-data/` is ignored).
