// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Silicon Laboratories Inc. https://www.silabs.com
// SPDX-FileCopyrightText: Z-Wave Alliance https://z-wavealliance.org
using NUnit.Framework;
using ZWave.CommandClasses;

namespace ZatsServicesTests
{
    [TestFixture]
    public class NlsStateSupportTests
    {
        [Test]
        public void SecureGet_ReportsCapability1_AndState0()
        {
            var support = new Zats.Services.NlsStateSupport();

            byte[] report = support.HandleCommand(NlsGet(), Zats.Services.SecuritySchemes.S2_ACCESS);

            Assert.AreEqual(new byte[] { 0x9F, 0x12, 0x01 }, report);
            COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_REPORT parsed = report;
            Assert.AreEqual((byte)1, parsed.properties1.capability);
            Assert.AreEqual((byte)0, parsed.properties1.nlsState);
            Assert.AreEqual((byte)0, parsed.properties1.reserved);
        }

        [Test]
        public void SecureSet1_ThenGet_ReportsState1()
        {
            var support = new Zats.Services.NlsStateSupport();

            byte[] setResponse = support.HandleCommand(NlsSet(0x01), Zats.Services.SecuritySchemes.S2_AUTHENTICATED);

            Assert.IsNull(setResponse);
            Assert.AreEqual((byte)1, support.State);
            Assert.AreEqual(new byte[] { 0x9F, 0x12, 0x03 }, support.HandleCommand(NlsGet(), Zats.Services.SecuritySchemes.S2_ACCESS));
        }

        [Test]
        public void ReservedSetValues_LeaveStateUnchanged()
        {
            var support = new Zats.Services.NlsStateSupport();
            support.HandleCommand(NlsSet(0x01), Zats.Services.SecuritySchemes.S2_ACCESS);

            Assert.IsNull(support.HandleCommand(NlsSet(0x00), Zats.Services.SecuritySchemes.S2_ACCESS));
            Assert.IsNull(support.HandleCommand(NlsSet(0x02), Zats.Services.SecuritySchemes.S0));
            Assert.IsNull(support.HandleCommand(new byte[] { COMMAND_CLASS_SECURITY_2_V2.ID, COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_SET.ID }, Zats.Services.SecuritySchemes.S2_UNAUTHENTICATED));

            Assert.AreEqual((byte)1, support.State);
        }

        [Test]
        public void NonSecureGetAndSet_AreIgnored()
        {
            var support = new Zats.Services.NlsStateSupport();

            Assert.IsNull(support.HandleCommand(NlsGet(), Zats.Services.SecuritySchemes.NONE));
            Assert.IsNull(support.HandleCommand(NlsSet(0x01), Zats.Services.SecuritySchemes.NONE));
            Assert.AreEqual((byte)0, support.State);
        }

        [Test]
        public void Reset_ClearsState_SetStateOnlyAccepts0And1()
        {
            var support = new Zats.Services.NlsStateSupport();

            support.SetState(1);
            support.SetState(2);
            Assert.AreEqual((byte)1, support.State);

            support.Reset();
            Assert.AreEqual((byte)0, support.State);
            Assert.AreEqual((byte)0x01, support.HandleCommand(NlsGet(), Zats.Services.SecuritySchemes.S2_UNAUTHENTICATED)[2]);

            support.SetState(0);
            Assert.AreEqual((byte)0, support.State);
        }

        [Test]
        public void OtherSecurity2Commands_DoNotChangeState()
        {
            var support = new Zats.Services.NlsStateSupport();

            Assert.IsNull(support.HandleCommand(
                new byte[] { COMMAND_CLASS_SECURITY_2.ID, COMMAND_CLASS_SECURITY_2.KEX_REPORT.ID, 0x0A, 0x02, 0x01 },
                Zats.Services.SecuritySchemes.S2_ACCESS));
            Assert.IsNull(support.HandleCommand(
                new byte[] { COMMAND_CLASS_SECURITY_2.ID, COMMAND_CLASS_SECURITY_2.SECURITY_2_NONCE_GET.ID, 0x01 },
                Zats.Services.SecuritySchemes.S2_ACCESS));

            Assert.AreEqual((byte)0, support.State);
        }

        static byte[] NlsGet()
        {
            return new byte[] { COMMAND_CLASS_SECURITY_2_V2.ID, COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_GET.ID };
        }

        static byte[] NlsSet(byte nlsState)
        {
            return new byte[] { COMMAND_CLASS_SECURITY_2_V2.ID, COMMAND_CLASS_SECURITY_2_V2.NLS_STATE_SET.ID, nlsState };
        }
    }
}
