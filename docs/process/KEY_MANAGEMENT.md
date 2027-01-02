# The two keys: make, keep, replace

For the owner. You do these steps yourself, on your own computer. Nobody else does them for you, and no assistant.

| Key | Signs | File | The public part goes into |
|---|---|---|---|
| Update key | versions and packages | `update-key-<name>.json` | `PEMS.Licensing/Crypto/trusted-update-keys.json` |
| Licence key | licences | `vendor-key-<name>.json` | `PEMS.Licensing/Crypto/trusted-keys.json` |

Each key has two parts. The **private part** signs. It is in the key file, locked with a passphrase. The **public part** only checks. It is no secret and goes into the program.
One key never does the work of the other.

Three rules:

- The key file and the passphrase never go into GitHub, e-mail, chat, a server or a shared folder.
- The key file and the passphrase are never in the same place.
- Nobody gets the passphrase, also not to help you.

## 1. Prepare the computer, once

1. Take your own computer. Its disk is encrypted (BitLocker), and only you sign in.
2. Take two empty USB sticks. Name them A and B.
3. Make a folder outside the code for the tool, for example `D:\pems-vendor`.
4. Copy `tools/PemsVendorTool/vendor.env.example` into it and name the copy `vendor.env`.
5. Open `vendor.env`. Write the folder at `VendorTool__DataDirectory` and your name at `VendorTool__OperatorName`. Save.
6. Open PowerShell in the folder of the code and start the tool:

   ```powershell
   $env:VENDOR_ENV_FILE = 'D:\pems-vendor\vendor.env'
   dotnet run --project tools/PemsVendorTool
   ```

7. Open `http://127.0.0.1:5290` in the browser. The tool answers only on this computer.

## 2. Make the update key

1. Turn off the network of the computer.
2. Open the page **Keys** and go to **Make the update key**.
3. Write a name with the year, for example `update-2027`.
4. Choose the folder. The one that stands there is `keys` in the folder of the tool. A folder on stick A is right too; then the stick is needed for each signature.
5. Think of a passphrase of at least five words that stand in no book and that you use nowhere else. Write it on paper.
6. Type it and press **Make the update key**. The page names the file.
7. Copy the line under **Public lines for the product**. Only this line leaves the computer.
8. Turn the network on again. Give the line to the developer, who puts it into `keys` of `trusted-update-keys.json` in a pull request.
9. Compare the line in the pull request with the line on the page. They must be the same, letter by letter. Then it may be merged.

The next version trusts the key. A version before that trusts none, so it takes no signed update.

## 3. Make the licence key

1. Do the steps of section 2, but in the part **Generate a licence key**. Use another name, for example `licence-2027`, and **another passphrase**.
2. The file goes into the folder `keys` of the tool.
3. Give the developer the content under **Public keys for the product (trusted-keys.json)**.

## 4. Keep two copies

1. Copy the folder `keys` and the file `ledger.sqlite` from the folder of the tool to stick A and to stick B.
2. Take out the sticks. Stick A stays with you, locked away. Stick B goes to **another building**, locked away.
3. Put the paper with the passphrases into a closed envelope. It lies in a third place, never with a stick.
4. Try each copy once: put in the stick and sign a trial folder or package with its key file:

   ```powershell
   dotnet run --project tools/PemsVendorTool -- sign <trial package.unsigned.zip> --key <key file on the stick>
   ```

   "Signed with" means that the file and the passphrase are right. Delete the trial afterwards.
5. Copy `ledger.sqlite` again after each licence and each version. The second copy of the library brings the ledger with it, but no key.
6. Look at both sticks once a year. Copy them to new sticks every three years.

## 5. Replace a key as planned

Do it every three years, or when a person who knew the passphrase leaves.

1. Make the new key as in section 2 or 3, with the new year in its name.
2. Ask the developer to **add** the public line. The old line stays.
3. Release a version and sign it with the **old** key. The installed programs trust that one, and get the new one with this version.
4. Wait until every client has this version. The page **Clients** of the tool shows it.
5. From now on sign with the new key only.
6. Ask the developer to give the old line an end: `"retired_after"` with the date. What was signed before stays valid.
7. Keep the old file for the time being. Older licences and versions name it.

## 6. A key is lost

The file is gone, or nobody knows the passphrase.

1. Try stick A, then stick B, and the passphrase from the envelope.
2. Does one work? Make the two copies again, as in section 4. You are done.
3. Does none work? Nobody can open the key, also not we. Make a new one, as in section 2 or 3.
4. **Update key:** installed programs do not know the new key, so they take no update file signed with it. Each client gets the next version with a new installer instead.
5. **Licence key:** licences that exist go on working. New ones work from the version that knows the new key.

## 7. Somebody else may have a key

A stick is gone, the computer was stolen, or somebody saw the passphrase. Do this on the same day. Do not wait until you are sure.

1. Sign nothing more with this key.
2. Make a new key on a clean computer, as in section 2 or 3.
3. Ask the developer to put in the new line and to **take out** the old one.
4. Release a version with it.
5. Tell each client by telephone: take no file from anybody until you bring the new version. Hand it over yourself, as an installer.
6. **Licence key:** issue every licence that is in use again with the new key. The page **Ledger** lists them. Each client sends the key of the page *Licence* of their program; paste it on the page **Issue**.
7. Write down what happened and when.
