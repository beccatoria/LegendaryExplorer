# Database compatibility fixtures

`AssetDB-upstream-v10.bin` was generated from `AssetDB-upstream-v10.json` using
BinaryPack 1.0.3 and the exact upstream `AssetDB.cs` at revision
`9e3cdfbee49a265dba4c4e8a6ec391a1d09a1181`. Only its namespace was renamed for
the independent generator. The shared material-filter helper was unchanged.
The JSON populates every upstream record list, including dialogue lines and
all five plot lists.

The save test compares the production v10 payload byte for byte with this
reference. It separately checks that v11 retains the fork's additional records
and that new archives contain exactly v11 and v10.

`AssetDB-v9.bin` covers reading an existing pre-merge fork database. New saves
do not write a v9 entry.
