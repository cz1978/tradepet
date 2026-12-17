from __future__ import annotations

import io
import json
import types
import unittest
from unittest.mock import patch
from datetime import datetime, timedelta, timezone
from pathlib import Path

from tradepet_mt5_worker import JsonLineEmitter, ReadOnlyMt5Api, TradePetMt5Worker, WorkerCommand


class FakeApi(ReadOnlyMt5Api):
    def __init__(self) -> None:
        self.account = types.SimpleNamespace(
            server="Test-Server", login=123, currency="USD", margin_mode=2,
            balance=1000.0, equity=992.0, profit=-8.0,
        )
        self.terminal = types.SimpleNamespace(connected=True, build=5833)
        self.position = types.SimpleNamespace(
            ticket=11, identifier=11, symbol="XAUUSD.s", type=0, volume=0.02,
            price_open=3352.0, price_current=3351.0, profit=-8.0, sl=0.0, tp=0.0,
            swap=-0.5,
            time_msc=1_777_000_000_000,
        )
        self.history = ()
        self.positions_result = (self.position,)
        self.orders_result = ()
        self.position_history_result = ()
        self.error = (0, "success")
        self.detected_offset = None
        self.query_ranges = []
        self.specification = types.SimpleNamespace(
            point=0.01, trade_tick_size=0.01, digits=2,
        )

    def initialize(self, terminal_path: str) -> bool:
        return True

    def shutdown(self) -> None:
        return None

    def terminal_info(self):
        return self.terminal

    def account_info(self):
        return self.account

    def positions(self):
        return self.positions_result

    def watch_symbols(self):
        return []

    def watch_tick(self, symbol):
        return None

    def orders(self):
        return self.orders_result

    def deals_between(self, date_from, date_to):
        self.query_ranges.append((date_from, date_to))
        return self.history

    def deals_for_position(self, position_id: int):
        return self.position_history_result

    def symbol_info(self, symbol: str):
        return self.specification

    def calculate_profit(self, side, symbol, volume, entry_price, exit_price):
        return -25.0

    def last_error(self):
        return self.error

    def timestamp_offset_seconds(self):
        return self.detected_offset


class WorkerTests(unittest.TestCase):
    def test_flat_account_reads_current_m5_wick_and_adjusts_server_time(self):
        api = FakeApi()
        api.positions_result = ()
        api.watch_symbols = lambda: ["XAUUSD.s"]
        stamp = 1_800_000_007
        api.watch_tick = lambda symbol: types.SimpleNamespace(time_msc=(stamp + 7200) * 1000, bid=103.0)
        api.watch_rates = lambda symbol: [
            dict(time=stamp - 7 + 7200 + i * 300, open=100, high=101, low=99, close=100)
            for i in range(-59, 1)]
        output = io.StringIO()
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        worker._set_server_utc_offset(7200)
        with patch("tradepet_mt5_worker.time.time", return_value=stamp):
            self.assertTrue(worker.emit_snapshot())
        payload = json.loads(output.getvalue().splitlines()[0])["payload"]
        self.assertEqual([], payload["positions"])
        watch = payload["marketWatch"]
        self.assertEqual("XAUUSD.s", watch["symbol"])
        self.assertEqual([stamp - 7, 100, 103, 99, 103], watch["bars"][-1])
        self.assertEqual(stamp, datetime.fromisoformat(watch["quotedAtUtc"].replace("Z", "+00:00")).timestamp())

    def test_missing_watch_history_does_not_interrupt_positions(self):
        api = FakeApi()
        api.watch_symbols = lambda: ["XAUUSD.s"]
        api.watch_tick = lambda symbol: types.SimpleNamespace(time_msc=1_800_000_007_000, bid=100.0)
        output = io.StringIO()
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        with patch("tradepet_mt5_worker.time.time", return_value=1_800_000_007), \
                patch.object(api, "watch_rates", side_effect=RuntimeError("syncing")):
            self.assertTrue(worker.emit_snapshot())
        payload = json.loads(output.getvalue().splitlines()[0])["payload"]
        self.assertEqual(1, len(payload["positions"]))
        self.assertNotIn("marketWatch", payload)

    @staticmethod
    def opening_deal():
        return types.SimpleNamespace(ticket=501, order=501, position_id=11, symbol="XAUUSD.s",
                                     type=0, entry=0, volume=0.02, price=3352.0, profit=0.0,
                                     commission=-0.1, swap=0.0, fee=0.0, time_msc=1_777_000_000_000)

    def test_unchanged_snapshots_keep_live_data_without_requerying_position_history(self) -> None:
        api = FakeApi()
        api.positions_result = (api.position, types.SimpleNamespace(**{**vars(api.position), "ticket": 12, "identifier": 12}))
        api.position_history_result = (self.opening_deal(),)
        output = io.StringIO()
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        with patch.object(api, "deals_for_position", wraps=api.deals_for_position) as history:
            for index in range(80):
                api.position.profit = -8.0 + index / 10
                with patch("tradepet_mt5_worker.time.monotonic", return_value=index * 0.25):
                    self.assertTrue(worker.emit_snapshot())
            self.assertEqual(2, history.call_count)
        snapshots = [json.loads(line) for line in output.getvalue().splitlines() if json.loads(line)["kind"] == "snapshot"]
        self.assertEqual(80, len(snapshots))
        self.assertAlmostEqual(-0.1, snapshots[-1]["payload"]["positions"][0]["profit"])

    def test_position_history_refreshes_on_trade_changes_and_bounded_expiry(self) -> None:
        api = FakeApi()
        api.position_history_result = (self.opening_deal(),)
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(io.StringIO()))
        with patch.object(api, "deals_for_position", wraps=api.deals_for_position) as history:
            with patch("tradepet_mt5_worker.time.monotonic", return_value=0):
                worker.emit_snapshot()
                api.position.volume = 0.01
                worker.emit_snapshot()
                api.position.type = 1
                worker.emit_snapshot()
                self.assertEqual(3, history.call_count)
            with patch("tradepet_mt5_worker.time.monotonic", return_value=30):
                worker.emit_snapshot()
            self.assertEqual(4, history.call_count)

    def test_empty_or_failed_position_history_retries_without_caching_failure(self) -> None:
        api = FakeApi()
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(io.StringIO()))
        with patch.object(api, "deals_for_position", wraps=api.deals_for_position) as history:
            for at in (0, 0.25, 0.5, 1):
                with patch("tradepet_mt5_worker.time.monotonic", return_value=at):
                    worker.emit_snapshot()
            self.assertEqual(2, history.call_count)
            api.position_history_result = None
            with patch("tradepet_mt5_worker.time.monotonic", return_value=2):
                self.assertFalse(worker._emit_open_position_history(api.positions_result))
                api.position_history_result = (self.opening_deal(),)
                self.assertTrue(worker._emit_open_position_history(api.positions_result))
            self.assertEqual(4, history.call_count)

    def test_position_history_cache_resets_for_account_clock_reconnect_and_closed_positions(self) -> None:
        api = FakeApi()
        api.position_history_result = (self.opening_deal(),)
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(io.StringIO()))
        worker.connect()
        with patch.object(api, "deals_for_position", wraps=api.deals_for_position) as history, \
                patch("tradepet_mt5_worker.time.monotonic", return_value=0):
            worker.emit_snapshot()
            api.account.login = 456
            worker.emit_snapshot()
            worker._set_server_utc_offset(3600)
            worker.emit_snapshot()
            worker.disconnect()
            worker.connect()
            worker.emit_snapshot()
            api.positions_result = ()
            worker.emit_snapshot()
            self.assertEqual({}, worker._position_history_cache)
            api.positions_result = (api.position,)
            worker.emit_snapshot()
            self.assertEqual(5, history.call_count)

    def test_partial_history_failure_does_not_cache_unemitted_deals(self) -> None:
        api = FakeApi()
        api.positions_result = (api.position, types.SimpleNamespace(**{**vars(api.position), "identifier": 12}))
        output = io.StringIO()
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        with patch.object(api, "deals_for_position", side_effect=[(self.opening_deal(),), None]):
            self.assertFalse(worker._emit_open_position_history(api.positions_result))
        self.assertEqual({}, worker._position_history_cache)
        api.position_history_result = (self.opening_deal(),)
        self.assertTrue(worker._emit_open_position_history(api.positions_result))
        deals = [json.loads(line) for line in output.getvalue().splitlines() if json.loads(line)["kind"] == "deals"]
        self.assertEqual(501, deals[0]["payload"]["deals"][0]["ticket"])

    def test_once_emits_only_allowed_envelope_kinds(self) -> None:
        output = io.StringIO()
        worker = TradePetMt5Worker("C:/terminal64.exe", FakeApi(), JsonLineEmitter(output))

        self.assertEqual(0, worker.run_once())

        envelopes = [json.loads(line) for line in output.getvalue().splitlines()]
        self.assertEqual(["hello", "connection", "snapshot", "deals"], [item["kind"] for item in envelopes])
        self.assertTrue(all(item["protocolVersion"] == "1.0" for item in envelopes))
        snapshot = envelopes[-2]
        self.assertEqual("Test-Server|123", snapshot["accountKey"])
        self.assertEqual("XAUUSD.s", snapshot["payload"]["positions"][0]["symbol"])
        self.assertEqual(-0.5, snapshot["payload"]["positions"][0]["swap"])
        self.assertEqual(
            {"symbol": "XAUUSD.s", "point": 0.01, "tickSize": 0.01, "digits": 2},
            snapshot["payload"]["symbolSpecifications"][0],
        )
        self.assertEqual(0, snapshot["payload"]["serverUtcOffsetSeconds"])

    def test_position_payload_estimates_account_currency_risk_when_stop_loss_exists(self) -> None:
        api = FakeApi()
        api.position.sl = 3349.0
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(io.StringIO()))

        payload = worker._position_payload(api.position)

        self.assertEqual(25.0, payload["initialRiskAmount"])

    def test_position_payload_keeps_snapshot_when_risk_estimate_fails(self) -> None:
        api = FakeApi()
        api.position.sl = 3349.0
        api.calculate_profit = lambda *_: (_ for _ in ()).throw(RuntimeError("symbol unavailable"))
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(io.StringIO()))

        payload = worker._position_payload(api.position)

        self.assertIsNone(payload["initialRiskAmount"])
        self.assertEqual("XAUUSD.s", payload["symbol"])

    def test_history_payload_contains_progress_and_cash_flow(self) -> None:
        output = io.StringIO()
        api = FakeApi()
        api.history = (
            types.SimpleNamespace(
                ticket=77, type=2, position_id=0, profit=500.0,
                commission=0.0, swap=0.0, fee=0.0, time_msc=1_777_000_000_000,
            ),
        )
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        self.assertTrue(worker.connect())
        worker._queue_history_years([2026])
        worker._emit_next_history_year()

        envelope = json.loads(output.getvalue().splitlines()[-1])
        self.assertEqual("deals", envelope["kind"])
        self.assertEqual(2026, envelope["payload"]["historySync"]["rangeYear"])
        self.assertFalse(envelope["payload"]["historySync"]["isComplete"])
        self.assertEqual(500.0, envelope["payload"]["cashFlows"][0]["amount"])
        self.assertLessEqual((api.query_ranges[-1][1] - api.query_ranges[-1][0]).days, 31)

    def test_server_offset_normalizes_we_trade_timestamps_and_query_time(self) -> None:
        worker = TradePetMt5Worker("C:/terminal64.exe", FakeApi(), JsonLineEmitter(io.StringIO()))
        worker._seen_deal_tickets.add(99)

        worker._apply_time_context({"serverUtcOffsetSeconds": 10_800})

        raw = datetime(2026, 8, 31, 4, 5, 39, 778000, tzinfo=timezone.utc)
        actual = raw - timedelta(hours=3)
        self.assertEqual(actual, worker._from_mt5_time(raw))
        self.assertEqual(raw, worker._to_mt5_time(actual))
        self.assertEqual(
            actual.isoformat().replace("+00:00", "Z"),
            worker._utc_from_mt5_milliseconds(int(raw.timestamp() * 1000)),
        )
        self.assertEqual(set(), worker._seen_deal_tickets)

    def test_detected_terminal_offset_wins_before_first_snapshot(self) -> None:
        api = FakeApi()
        api.detected_offset = 10_800
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(io.StringIO()))

        self.assertTrue(worker.connect())

        self.assertEqual(10_800, worker._server_utc_offset_seconds)
        payload = worker._position_payload(api.position)
        expected = datetime.fromtimestamp(api.position.time_msc / 1000 - 10_800, timezone.utc)
        self.assertEqual(expected.isoformat().replace("+00:00", "Z"), payload["openedAtUtc"])

    def test_exact_server_day_refresh_reemits_seen_deals_with_date(self) -> None:
        output = io.StringIO()
        api = FakeApi()
        api.history = (
            types.SimpleNamespace(
                ticket=88, order=89, position_id=90, symbol="BTCUSD", type=0, entry=1,
                volume=0.01, price=78_000.0, profit=1.54, commission=0.0, swap=0.0, fee=0.0,
                time_msc=1_777_000_000_000,
            ),
        )
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        self.assertTrue(worker.connect())
        worker._seen_deal_tickets.add(88)

        worker._emit_server_day("2026-08-31")

        envelope = json.loads(output.getvalue().splitlines()[-1])
        self.assertEqual("2026-08-31", envelope["serverDate"])
        self.assertEqual(88, envelope["payload"]["deals"][0]["ticket"])
        self.assertEqual(datetime(2026, 8, 31, tzinfo=timezone.utc), api.query_ranges[-1][0])
        self.assertEqual(datetime(2026, 9, 1, tzinfo=timezone.utc), api.query_ranges[-1][1])

    def test_failed_snapshot_query_emits_error_without_empty_snapshot(self) -> None:
        output = io.StringIO()
        api = FakeApi()
        api.positions_result = None
        api.error = (-1, "positions unavailable")
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        self.assertTrue(worker.connect())

        self.assertFalse(worker.emit_snapshot())

        envelopes = [json.loads(line) for line in output.getvalue().splitlines()]
        self.assertNotIn("snapshot", [item["kind"] for item in envelopes])
        self.assertEqual("error", envelopes[-1]["kind"])
        self.assertEqual("positions_get", envelopes[-1]["payload"]["operation"])

    def test_failed_incremental_history_does_not_advance_cursor(self) -> None:
        output = io.StringIO()
        api = FakeApi()
        api.history = None
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        self.assertTrue(worker.connect())
        before = worker._history_from

        self.assertFalse(worker.emit_new_deals())

        self.assertEqual(before, worker._history_from)
        self.assertFalse(worker._deal_history_initialized)
        self.assertEqual("error", json.loads(output.getvalue().splitlines()[-1])["kind"])

    def test_failed_history_chunk_retries_before_completion(self) -> None:
        output = io.StringIO()
        api = FakeApi()
        api.history = None
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(output))
        self.assertTrue(worker.connect())
        worker._queue_history_years([2025])

        self.assertFalse(worker._emit_next_history_year())

        self.assertEqual((2025, 12), worker._history_retry)
        envelopes = [json.loads(line) for line in output.getvalue().splitlines()]
        self.assertNotIn("historySync", envelopes[-1]["payload"])
        self.assertFalse(any(
            item["kind"] == "deals" and item["payload"].get("historySync", {}).get("isComplete")
            for item in envelopes
        ))

    def test_history_retry_reemits_deals_already_sent_before_persistence_failure(self) -> None:
        api = FakeApi()
        api.history = (types.SimpleNamespace(ticket=9001, order=9001, position_id=10, symbol="TEST",
            type=0, entry=1, volume=1.0, price=100.0, profit=25.0, commission=0.0, swap=0.0,
            fee=0.0, time_msc=1_741_564_800_000, reason=0, comment=""),)
        output = io.StringIO()
        worker = TradePetMt5Worker("C:/fake/terminal64.exe", api, JsonLineEmitter(output))
        worker._seen_deal_tickets.add(9001)
        worker._pending_history_years.put((2025, 1))
        worker._history_year_source_counts[2025] = 0
        self.assertTrue(worker._emit_next_history_year())
        message = json.loads(output.getvalue().splitlines()[-1])["payload"]
        self.assertEqual([9001], [deal["ticket"] for deal in message["deals"]])
        self.assertTrue(message["historySync"]["isComplete"])

    def test_run_retries_failed_last_month_after_queue_becomes_empty(self) -> None:
        class FinalChunkApi(FakeApi):
            january_calls = 0

            def deals_between(self, date_from, date_to):
                if date_from == datetime(2025, 1, 1, tzinfo=timezone.utc):
                    self.january_calls += 1
                    return None if self.january_calls == 1 else ()
                return ()

        api = FinalChunkApi()
        output = io.StringIO()
        worker = TradePetMt5Worker("C:/fake/terminal64.exe", api, JsonLineEmitter(output))
        self.assertTrue(worker.connect())
        worker._pending_history_years.put((2025, 1))
        worker._history_year_source_counts[2025] = 0
        ticks = iter(range(0, 1000, 2))
        cycles = 0

        def sleep(_):
            nonlocal cycles
            cycles += 1
            if cycles >= 5:
                worker.enqueue_command(WorkerCommand("shutdown", {}))

        with patch("tradepet_mt5_worker.time.monotonic", side_effect=lambda: next(ticks)), \
             patch("tradepet_mt5_worker.time.sleep", side_effect=sleep):
            worker.run()
        self.assertEqual(2, api.january_calls)
        self.assertIsNone(worker._history_retry)
        messages = [json.loads(line) for line in output.getvalue().splitlines()]
        self.assertTrue(any(message["payload"].get("historySync", {}).get("isComplete") for message in messages))

    def test_account_change_on_reconnect_clears_previous_session_state(self) -> None:
        api = FakeApi()
        worker = TradePetMt5Worker("C:/terminal64.exe", api, JsonLineEmitter(io.StringIO()))
        self.assertTrue(worker.connect())
        worker._seen_deal_tickets.add(999)
        worker._queue_history_years([2025])
        worker.disconnect()
        api.account.login = 456

        self.assertTrue(worker.connect())

        self.assertEqual(set(), worker._seen_deal_tickets)
        self.assertTrue(worker._pending_history_years.empty())
        self.assertEqual(set(), worker._queued_history_years)

    def test_worker_source_contains_no_trade_mutation_call(self) -> None:
        source = Path(__file__).with_name("tradepet_mt5_worker.py").read_text(encoding="utf-8")
        forbidden = "order" + "_send"
        self.assertNotIn(forbidden, source)


if __name__ == "__main__":
    unittest.main()
