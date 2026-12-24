"""For the Windows build only: leaves one tweak switched on, as if avgstef had applied it, with the original value 7."""
import os
import pathlib
import sqlite3
import winreg

folder = pathlib.Path(os.environ["APPDATA"]) / "avgstef"
folder.mkdir(exist_ok=True)
with sqlite3.connect(folder / "avgstef.db") as db:
    db.execute(
        """CREATE TABLE IF NOT EXISTS tweak_backups (
            id INTEGER PRIMARY KEY AUTOINCREMENT, tweak_id TEXT NOT NULL, hive TEXT NOT NULL, key_path TEXT NOT NULL,
            value_name TEXT NOT NULL, value_existed INTEGER NOT NULL, value_type TEXT NULL, value TEXT NULL,
            created_key_root TEXT NULL, saved_at TEXT NOT NULL)"""
    )
    db.execute(
        "INSERT INTO tweak_backups (tweak_id, hive, key_path, value_name, value_existed, value_type, value, saved_at) "
        "VALUES (?, ?, ?, ?, 1, ?, ?, ?)",
        ("input.mouse-acceleration", "CurrentUser", r"Control Panel\Mouse", "MouseSpeed", "String", "7", "2026-01-01T00:00:00.0000000+00:00"),
    )
db.close()
with winreg.CreateKey(winreg.HKEY_CURRENT_USER, r"Control Panel\Mouse") as key:
    winreg.SetValueEx(key, "MouseSpeed", 0, winreg.REG_SZ, "0")
