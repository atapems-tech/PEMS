# The signing key: make, keep, replace

For the owner. You do these steps yourself, on your own computer. Nobody else does them for you, and no assistant.

**One key signs everything:** licences, versions, updates and packages. Each kind of file says in its signed part what it is, so a licence is never taken for an
update, or the other way round.

The key has two parts. The **private part** signs. It is in the file `vendor-key-<name>.json`, locked with a passphrase. The **public part** only checks. It is no
secret and goes into the program (`PEMS.Licensing/Crypto/trusted-keys.json`).

Three rules:

- The key file and the passphrase never go into GitHub, e-mail, chat, a server or a shared folder.
- The key file and the passphrase are never in the same place.
- Nobody gets the passphrase, also not to help you.

## 1. Prepare the computer, once

1. Take your own computer. Its disk is encrypted (BitLocker), and only you sign in.
2. Make a folder outside the code for the tool, for example `D:\pems-vendor`. Copy `tools/PemsVendorTool/vendor.env.example` into it and name the copy `vendor.env`.
3. Open `vendor.env`. Write the folder at `VendorTool__DataDirectory` and your name at `VendorTool__OperatorName`. Save.
4. Open PowerShell in the folder of the code and start the tool:

   ```powershell
   $env:VENDOR_ENV_FILE = 'D:\pems-vendor\vendor.env'
   dotnet run --project tools/PemsVendorTool
   ```

5. Open `http://127.0.0.1:5290` in the browser. The tool answers only on this computer.

## 2. Make the key

1. Think of a passphrase of at least five words that stand in no book and that you use nowhere else. Write it on paper.
2. Open the page **Keys**. Write a name with the year, for example `pems-2027`, and the passphrase. Press **Make the key**.
3. Give the developer the text under **For the program (trusted-keys.json)**. Only this text leaves the computer.
4. Compare it with the pull request, letter by letter. Then it may be merged.

The next version trusts the key. When you sign, the tool asks for the passphrase once and forgets it after 30 minutes without a signature.

## 3. Keep two copies

1. Take two empty USB sticks. Copy the folder `keys` and the file `ledger.sqlite` from the folder of the tool to both.
2. One stick stays with you, locked away. The other goes to **another building**, locked away.
3. Put the paper with the passphrase into a closed envelope. It lies in a third place, never with a stick.
4. Try each stick once: sign a trial package with the key file on it. "Signed with" means that the file and the passphrase are right. Delete the trial afterwards.

   ```powershell
   dotnet run --project tools/PemsVendorTool -- sign <trial package.unsigned.zip> --key <key file on the stick>
   ```

5. Copy `ledger.sqlite` again after each licence and each version. Look at both sticks once a year, and take new ones every three years.

## 4. Replace the key as planned

Do it every three years, or when a person who knew the passphrase leaves.

1. Make a new key as in section 2, with the new year in its name. The developer **adds** its public line; the old line stays.
2. Release a version and sign it with the **old** key. The installed programs trust that one, and get the new one with this version.
3. Wait until every client has this version. The page **Clients** of the tool shows it. From then on sign with the new key only.
4. The developer gives the old line an end: `"retired_after"` with the date. What was signed before stays valid. Keep the old file.

## 5. The key is lost

The file is gone, or nobody knows the passphrase. Try both sticks and the envelope first. Does one work? Make the two copies again. You are done.

Does none work? Nobody can open the key, also not we. Make a new one, as in section 2. Licences that exist go on working. Installed programs do not know the new
key, so each client gets the next version with a new installer instead of an update file; new licences work from that version on.

## 6. Somebody else may have the key

A stick is gone, the computer was stolen, or somebody saw the passphrase. Do this on the same day. Do not wait until you are sure.

1. Sign nothing more with this key. Make a new one on a clean computer, as in section 2.
2. The developer puts in the new line and **takes out** the old one. Release a version with it.
3. Tell each client by telephone: take no file from anybody until you bring the new version. Hand it over yourself, as an installer.
4. Issue every licence that is in use again with the new key. The page **Ledger** lists them. Each client sends the key of the page *Licence* of their program; paste
   it on the page **Issue**.
5. Write down what happened and when.
