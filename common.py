import os, sys, time, pyodbc

SERVER = os.environ.get("DB_SERVER")
DATABASE = os.environ.get("DB_NAME")
def connect():
    user, pwd = os.environ.get("DB_USER"), os.environ.get("DB_PASSWORD")
    if not user or not pwd:
        sys.exit("DB_USER / DB_PASSWORD set pannunga.")
    return pyodbc.connect(
        "DRIVER={ODBC Driver 17 for SQL Server};"
        f"SERVER={SERVER};DATABASE={DATABASE};UID={user};PWD={{{pwd.replace('}', '}}')}}}")

def q(name):
    return "[" + name.replace("]", "]]") + "]"

class Log:
    def __init__(self, prefix):
        os.makedirs("logs", exist_ok=True)
        self.f = open(f"logs/{prefix}_{time.strftime('%Y%m%d_%H%M%S')}.log", "w", encoding="utf-8")
    def __call__(self, text=""):
        print(text, flush=True)
        self.f.write(text + "\n")
        self.f.flush()