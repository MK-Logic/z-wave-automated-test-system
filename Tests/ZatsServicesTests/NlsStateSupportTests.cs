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

        [Test]
        public void SetUsesSharedContext()
        {
            var context = new ZWave.Devices.NlsContext { NlsCapable = true };
            var support = new Zats.Services.NlsStateSupport(context);

            support.HandleCommand(NlsSet(0x01), Zats.Services.SecuritySchemes.S2_ACCESS);

            Assert.AreEqual((byte)1, context.OwnNlsState);
        }

        [Test]
        public void NodeListGet_AnsweredOnlyBySisOrPrimaryWithNlsEnabled()
        {
            var context = new ZWave.Devices.NlsContext { OwnNodeId = 1, NlsCapable = true };
            var support = new Zats.Services.NlsStateSupport(context);

            Assert.IsNull(support.HandleCommand(NodeListGet(0), Zats.Services.SecuritySchemes.S2_ACCESS, 2), "not SIS yet");

            context.OnNetworkReset(true);
            context.OnNodeBootstrapped(2, 0x84, true);
            context.OnNodeNlsEnabled(2);

            byte[] report = support.HandleCommand(NodeListGet(0), Zats.Services.SecuritySchemes.S2_ACCESS, 2);
            Assert.AreEqual(new byte[] { 0x9F, 0x10, 0x02, 0x80, 0x01, 0x00, 0x80, 0x02, 0x84, 0x00, 0x00 }, report);

            context.SetOwnStateForTest(0);
            Assert.IsNull(support.HandleCommand(NodeListGet(0), Zats.Services.SecuritySchemes.S2_ACCESS, 2), "own NLS disabled");
        }

        [Test]
        public void NodeListGet_NonSecure_IsIgnored()
        {
            var context = new ZWave.Devices.NlsContext { OwnNodeId = 1, NlsCapable = true };
            context.OnNetworkReset(true);
            var support = new Zats.Services.NlsStateSupport(context);

            Assert.IsNull(support.HandleCommand(NodeListGet(0), Zats.Services.SecuritySchemes.NONE, 2));
        }

        [Test]
        public void NodeListGet_UsesLongRangePayload_ForLongRangeRequester()
        {
            var context = new ZWave.Devices.NlsContext { OwnNodeId = 1, NlsCapable = true };
            context.OnNetworkReset(true);
            for (ushort id = 256; id < 276; id++)
            {
                context.OnNodeBootstrapped(id, 0x02, true);
                context.OnNodeNlsEnabled(id);
            }
            var support = new Zats.Services.NlsStateSupport(context)
            {
                MaxPayloadClassic = 30,
                MaxPayloadLongRange = 120
            };

            byte[] classic = support.HandleCommand(NodeListGet(0), Zats.Services.SecuritySchemes.S2_ACCESS, 2);
            byte[] longRange = support.HandleCommand(NodeListGet(0), Zats.Services.SecuritySchemes.S2_ACCESS, 300);

            Assert.LessOrEqual(classic.Length, 30 - Zats.Services.NlsStateSupport.S2Overhead);
            Assert.LessOrEqual(longRange.Length, 120 - Zats.Services.NlsStateSupport.S2Overhead);
            Assert.Greater(longRange[2], classic[2]);
        }

        [Test]
        public void MaxPayloadSizes_LiveInTheSharedContext()
        {
            var context = new ZWave.Devices.NlsContext();
            var support = new Zats.Services.NlsStateSupport(context)
            {
                MaxPayloadClassic = 40,
                MaxPayloadLongRange = 140
            };

            Assert.AreEqual(40, context.MaxPayloadClassic);
            Assert.AreEqual(140, context.MaxPayloadLongRange);
            context.MaxPayloadClassic = 46;
            Assert.AreEqual(46, support.MaxPayloadClassic);
        }

        [Test]
        public void NewSupport_UsesTheSmallestClassicPayload()
        {
            var support = new Zats.Services.NlsStateSupport();
            Assert.AreEqual(Zats.Services.NlsStateSupport.DefaultMaxPayload, support.MaxPayloadClassic);
            Assert.AreEqual(Zats.Services.NlsStateSupport.DefaultMaxPayload, support.MaxPayloadLongRange);
        }

        static byte[] NodeListGet(ushort start)
        {
            return ZWave.Devices.NlsNodeListCodec.BuildGet(start);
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
