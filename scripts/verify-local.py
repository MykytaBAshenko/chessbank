#!/usr/bin/env python3
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

GATEWAY = "http://localhost:8080"
SEED_PASSWORD = os.environ.get("CHESSBANK_SEED_PASSWORD", "password")  # nosec B105 - local test fixture default
NEW_USER_PASSWORD = os.environ.get("CHESSBANK_TEST_REG_PASSWORD", "password123")  # nosec B105 - ephemeral test user


def req(url, method="GET", data=None, token=None, headers=None):
    parsed = urllib.parse.urlparse(url)
    if parsed.scheme not in ("http", "https"):
        raise ValueError(f"Unsupported URL scheme: {parsed.scheme}")
    hdrs = dict(headers or {})
    body = None
    if data is not None and not isinstance(data, (bytes, bytearray)):
        body = json.dumps(data).encode("utf-8")
        hdrs.setdefault("Content-Type", "application/json")
    elif isinstance(data, (bytes, bytearray)):
        body = data
    if token:
        hdrs["Authorization"] = f"Bearer {token}"
    r = urllib.request.Request(url, data=body, headers=hdrs, method=method)
    try:
        with urllib.request.urlopen(r, timeout=15) as resp:  # nosec B310 - scheme validated to http/https above
            raw = resp.read().decode("utf-8", errors="replace")
            return resp.status, (json.loads(raw) if raw.strip().startswith(("{", "[")) else raw)
    except urllib.error.HTTPError as e:
        raw = e.read().decode("utf-8", errors="replace")
        return e.code, raw


def assert_true(cond, msg):
    if not cond:
        print(f"FAIL: {msg}")
        sys.exit(1)
    print(f"PASS: {msg}")


def wait_until(fn, timeout=25, interval=1.0, label="condition"):
    deadline = time.time() + timeout
    last_err = None
    while time.time() < deadline:
        try:
            res = fn()
            if res:
                return res
        except Exception as e:
            last_err = e
        time.sleep(interval)
    assert_true(False, f"Timed out waiting for {label} (last={last_err})")


def main():
    # 1. Health endpoints
    st, _ = req(f"{GATEWAY}/health")
    assert_true(st == 200, "Gateway /health returns 200")

    for port in range(5001, 5009):
        st, _ = req(f"http://localhost:{port}/health/live")
        assert_true(st == 200, f"Service on :{port} /health/live returns 200")

    # 2. Frontends
    for url, name in [("http://localhost:4200", "bank-app"), ("http://localhost:4201", "admin-app")]:
        st, _ = req(url)
        assert_true(st == 200, f"Frontend {name} ({url}) returns 200")

    # 3. Seeded logins
    st, u1_auth = req(f"{GATEWAY}/api/auth/login", "POST", {"usernameOrEmail": "localuser1", "password": SEED_PASSWORD})
    assert_true(st == 200 and "token" in u1_auth, "Seeded localuser1 login works")
    u1_tok = u1_auth["token"]
    u1_id = u1_auth["user"]["id"]

    st, u2_auth = req(f"{GATEWAY}/api/auth/login", "POST", {"usernameOrEmail": "localuser2", "password": SEED_PASSWORD})
    assert_true(st == 200 and "token" in u2_auth, "Seeded localuser2 login works")
    u2_tok = u2_auth["token"]
    u2_id = u2_auth["user"]["id"]

    st, adm_auth = req(f"{GATEWAY}/api/auth/login", "POST", {"usernameOrEmail": "localadmin", "password": SEED_PASSWORD})
    assert_true(st == 200 and adm_auth["user"]["role"] == "Admin", "Seeded localadmin login works")
    adm_tok = adm_auth["token"]

    # 4. Initial seeded balances + transactions
    st, u1_bals = req(f"{GATEWAY}/api/balance/me", token=u1_tok)
    bal_map = {b["currency"]: b["amount"] for b in u1_bals}
    assert_true(bal_map.get("USD", 0) > 0 and bal_map.get("EUR", 0) >= 100000,
                f"localuser1 balances populated ({bal_map})")
    st, u1_txs = req(f"{GATEWAY}/api/balance/transactions", token=u1_tok)
    assert_true(len(u1_txs) >= 2, f"localuser1 has >= 2 seed transactions ({len(u1_txs)})")

    # 5. Register new user -> Kafka -> wallets + welcome email
    suffix = uuid.uuid4().hex[:6]
    reg_payload = {
        "username": f"verify_{suffix}",
        "email": f"verify_{suffix}@chessbank.local",
        "password": NEW_USER_PASSWORD,
        "firstName": "Verify",
        "lastName": "Tester",
        "phone": "+1-555-9999",
        "dateOfBirth": "1996-05-05",
        "address": "99 Test Lane"
    }
    st, reg = req(f"{GATEWAY}/api/auth/register", "POST", reg_payload)
    assert_true(st == 201 and reg["user"]["isVerified"] is False, "New user registration returns 201 & unverified")
    new_tok = reg["token"]

    def check_new_wallets():
        s, b = req(f"{GATEWAY}/api/balance/me", token=new_tok)
        return len(b) == 2 if s == 200 else False

    wait_until(check_new_wallets, label="Kafka new user wallet initialization")
    print("PASS: Kafka initialized USD & EUR wallets for newly registered user")

    # 6. Redeem cheatcode 10000EURO -> Kafka
    st, _ = req(f"{GATEWAY}/api/balance/cheatcode", "POST", {"code": "10000EURO"}, token=new_tok)
    assert_true(st == 202, "Cheatcode 10000EURO queued (202 Accepted)")

    def check_cheatcode_credited():
        _, b = req(f"{GATEWAY}/api/balance/me", token=new_tok)
        eur = next((x["amount"] for x in b if x["currency"] == "EUR"), 0)
        return eur == 10000

    wait_until(check_cheatcode_credited, label="Kafka cheatcode credit 10000 EUR")
    print("PASS: Cheatcode 10000EURO credited 10000 EUR via Kafka")

    # 7. Transfer 250 USD localuser1 -> localuser2 + overdraft rejection
    _, before_u2 = req(f"{GATEWAY}/api/balance/me", token=u2_tok)
    u2_usd_before = next(x["amount"] for x in before_u2 if x["currency"] == "USD")

    st, _ = req(f"{GATEWAY}/api/balance/transfer", "POST",
                 {"toUserId": u2_id, "currency": "USD", "amount": 250, "description": "E2E test"}, token=u1_tok)
    assert_true(st == 202, "Transfer 250 USD queued (202 Accepted)")

    def check_transfer_settled():
        _, b = req(f"{GATEWAY}/api/balance/me", token=u2_tok)
        usd = next(x["amount"] for x in b if x["currency"] == "USD")
        return usd == u2_usd_before + 250

    wait_until(check_transfer_settled, label="Kafka transfer settlement")
    print("PASS: Transfer 250 USD settled via Kafka")

    st, _ = req(f"{GATEWAY}/api/balance/transfer", "POST",
                 {"toUserId": u2_id, "currency": "USD", "amount": 99999999, "description": "Overdraft"}, token=u1_tok)
    assert_true(st == 400, "Overdraft transfer rejected with 400")

    # 8. Identity verification upload -> Azurite + Kafka -> Verified + Mailpit email
    png_bytes = b"\x89PNG\r\n\x1a\n" + (b"\x00" * 120)
    boundary = "----ChessBankBoundary7MA4YWxkTrZu0gW"
    multipart_body = (
        f"--{boundary}\r\n"
        f"Content-Disposition: form-data; name=\"documentImage\"; filename=\"passport.png\"\r\n"
        f"Content-Type: image/png\r\n\r\n"
    ).encode("utf-8") + png_bytes + f"\r\n--{boundary}--\r\n".encode("utf-8")

    st, _ = req(
        f"{GATEWAY}/api/verification/submit",
        "POST",
        data=multipart_body,
        token=new_tok,
        headers={"Content-Type": f"multipart/form-data; boundary={boundary}"}
    )
    assert_true(st == 202, "Verification document upload accepted (202)")

    def check_user_verified():
        _, me = req(f"{GATEWAY}/api/users/me", token=new_tok)
        return me.get("isVerified") is True

    wait_until(check_user_verified, timeout=30, label="Kafka verification.completed -> UserManagementService")
    print("PASS: Identity verification completed via Azurite + Kafka -> User isVerified=true")

    def check_mailpit():
        s, mail = req("http://localhost:8025/api/v1/messages")
        return mail.get("total", 0) >= 1 if s == 200 and isinstance(mail, dict) else False

    wait_until(check_mailpit, timeout=20, label="Mailpit critical email delivery")
    print("PASS: Critical notification email captured in Mailpit")

    # 9. Friendship & Chat
    st, friends = req(f"{GATEWAY}/api/friends", token=u1_tok)
    assert_true(st == 200 and len(friends) >= 1, "Seeded friendship exists for localuser1")

    st, rooms = req(f"{GATEWAY}/api/chat/rooms", token=u1_tok)
    assert_true(st == 200 and len(rooms) >= 1, "Seeded chat room exists")
    st, msg_res = req(f"{GATEWAY}/api/chat/rooms/{rooms[0]['id']}/messages", "POST", {"content": "E2E ping"}, token=u1_tok)
    assert_true(st in (200, 201), "Chat message sent and persisted")

    # 10. Staked Chess game -> moves -> resign -> Kafka settlement
    _, u2_before_chess = req(f"{GATEWAY}/api/balance/me", token=u2_tok)
    u2_usd_pre_chess = next(x["amount"] for x in u2_before_chess if x["currency"] == "USD")

    st, game = req(f"{GATEWAY}/api/chess/games", "POST", {
        "roomName": "E2E Staked Table",
        "currency": "USD",
        "stakeAmount": 50,
        "initialTimeSeconds": 300,
        "incrementSeconds": 0
    }, token=u1_tok)
    assert_true(st in (200, 201), "Staked chess room created")
    gid = game["id"]

    st, _ = req(f"{GATEWAY}/api/chess/games/{gid}/join", "POST", {}, token=u2_tok)
    assert_true(st == 200, "localuser2 joined staked chess game")

    st, _ = req(f"{GATEWAY}/api/chess/games/{gid}/move", "POST", {"from": "e2", "to": "e4"}, token=u1_tok)
    assert_true(st == 200, "White legal opening e2->e4 accepted")

    st, _ = req(f"{GATEWAY}/api/chess/games/{gid}/move", "POST", {"from": "e7", "to": "e5"}, token=u2_tok)
    assert_true(st == 200, "Black legal reply e7->e5 accepted")

    st, _ = req(f"{GATEWAY}/api/chess/games/{gid}/resign", "POST", {}, token=u1_tok)
    assert_true(st == 200, "White resigned")

    def check_chess_payout():
        _, b = req(f"{GATEWAY}/api/balance/me", token=u2_tok)
        usd = next(x["amount"] for x in b if x["currency"] == "USD")
        # 100 USD pot minus 0.50 + 1% (1.50 USD) bank commission = 98.50 payout (+48.50 net)
        return usd == u2_usd_pre_chess + 48.5

    wait_until(check_chess_payout, timeout=25, label="Kafka chess payout settlement")
    print("PASS: Staked chess game settled via Kafka (+48.50 USD net after 1.50 USD bank fee)")

    # 11. Admin dashboard, cheatcode creation, audit logs
    st, dash = req(f"{GATEWAY}/api/admin/dashboard", token=adm_tok)
    assert_true(st == 200 and dash.get("totalUsers", 0) >= 3, "Admin dashboard aggregation works")

    code_name = f"E2E{suffix.upper()}"
    st, _ = req(f"{GATEWAY}/api/admin/cheatcodes", "POST", {"code": code_name, "currency": "USD", "amount": 500}, token=adm_tok)
    assert_true(st in (200, 201), f"Admin created cheatcode {code_name}")

    st, audits = req(f"{GATEWAY}/api/admin/audit-logs", token=adm_tok)
    assert_true(st == 200 and len(audits) >= 1, "Admin audit log recorded")

    print("\nALL 11 END-TO-END CHECKS PASSED!")


if __name__ == "__main__":
    main()
