"""Checks on the audio bank as shipped. No raw recording required."""

from io import BytesIO
from pathlib import Path
import struct
import unittest

import numpy as np


BANK = Path(__file__).resolve().parents[1] / "Assets/Resources/Sound/Engines.bytes"


class CylinderSamples(unittest.TestCase):
    def test_steady_rotations(self):
        self.assertTrue(BANK.is_file())
        data = BytesIO(BANK.read_bytes())
        tag, rate, count = struct.unpack("<4sII", data.read(12))

        self.assertEqual((tag, rate, count), (b"SDV1", 16000, 4))
        self.assertLess(BANK.stat().st_size, 420000)

        for name in (b"Seat", b"Auto", b"Van ", b"City"):
            role, rpm, size = struct.unpack("<4sfI", data.read(12))
            x = np.frombuffer(data.read(size * 2), "<i2").astype(float) / 32768
            delta = np.diff(np.append(x, x[0]))
            rms = np.std(x)

            self.assertEqual(role, name)
            self.assertGreater(size, 2 * rate)
            self.assertLess(size, 4 * rate)
            self.assertGreater(rpm, 500)
            self.assertLess(rpm, 1050)
            self.assertLess(abs(np.mean(x)), .002)
            self.assertLess(np.max(abs(x)), .975)
            self.assertLess(abs(delta[-1]), 4.8 * np.std(delta))
            self.assertAlmostEqual(rms, .178, delta=.012)

            period = round(rate * 120 / rpm)
            correlation = np.mean(x * np.roll(x, period)) / (rms * rms)

            self.assertGreater(correlation, .34, name)

        self.assertEqual(data.read(), b"")
