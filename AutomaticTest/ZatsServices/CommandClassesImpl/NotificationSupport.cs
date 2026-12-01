// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Silicon Laboratories Inc. <https://www.silabs.com>
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading;
using Utils;
using Utils.UI.Enums;
using ZatsServices_netcore.CommandClassesImpl.Definitions.Interfaces;
using ZWave;
using ZWave.BasicApplication;
using ZWave.BasicApplication.Operations;
using ZWave.CommandClasses;
using ZWave.Configuration;
using ZWave.Devices;
using ZWave.Enums;
using ZWave.Xml.Application;

// ToDo: Supervision Report Status 'Working' for NotificationSet (optional)
// Done: Support for pull nodes partially removed

namespace Zats.Services
{
    [CommandClassName("Notification Command Class")]
    [CommandClassId(COMMAND_CLASS_NOTIFICATION_V3.ID)]
    [MinVersion(1)]
    [MaxVersion(8)]
    public class NotificationSupport : CommandClassSupport
    {
        private NotificationSupportData NotificationSupportData { get; set; }
        public override CommandClassSupportData CommandClassSupportData
        {
            get { return NotificationSupportData; }
            set { NotificationSupportData = (NotificationSupportData)value; }
        }

        private SvResultNames ResultForSv = SvResultNames.Undefined;

        public const int HighestV2AlarmType = 0x0B;

        public NotificationSupport()
            : this(new NotificationSupportData() { })
        { }

        public NotificationSupport(NotificationSupportData notificationSupportData)
            : base(COMMAND_CLASS_NOTIFICATION_V3.ID)
        {
            NotificationSupportData = notificationSupportData;
        }

        protected override void OnHandledDelayed(DataReceivedUnit ou)
        {
            ou.SetNextActionItems();

            if (MatchesDestinationEndPoint())
            {
                var sendDstNode = new NodeTag(ReceivedAchData.DstNode.Id, DstNode.EndPointId);
                var sendSrcNode = ReceivedAchData.SrcNode;
                byte[] command = ReceivedAchData.Command;
                var scheme = (ZWave.Enums.SecuritySchemes)ReceivedAchData.SecurityScheme;
                bool isHandlingAllowed = IsHandlingAllowed(Network, command, scheme, Secure);

                ResultForSv = SvResultNames.Undefined;
                if (isHandlingAllowed && command != null && command.Length > 1 && NotificationSupportData != null)
                {
                    byte[] rpt = null;
                    if (command[1] == COMMAND_CLASS_NOTIFICATION_V8.NOTIFICATION_GET.ID && !IsSupervised())
                    {
                        // COMMAND_CLASS_ALARM.ALARM_GET.ID equals COMMAND_CLASS_NOTIFICATION_V8.NOTIFICATION_GET.ID
                        if (command.Length == 3)
                        {
                            rpt = PrepareAlarmV1ReportCmd(command);
                        }
                        else if (command.Length == 4)
                        {
                            rpt = PrepareAlarmV2ReportCmd(command);
                        }
                        else /*if (command.Length == 5)*/
                        {
                            rpt = PrepareNotificationV3ReportCmd(command);
                        }

                    }
                    else if (command[1] == COMMAND_CLASS_NOTIFICATION_V8.NOTIFICATION_SUPPORTED_GET.ID && !IsSupervised())
                    {
                        // COMMAND_CLASS_ALARM_V2.ALARM_TYPE_SUPPORTED_GET.ID equals COMMAND_CLASS_NOTIFICATION_V8.NOTIFICATION_SUPPORTED_GET.ID
                        rpt = PrepareAlarmV2OrNotificationSupportedReport();
                    }
                    else if (command[1] == COMMAND_CLASS_NOTIFICATION_V8.EVENT_SUPPORTED_GET.ID && !IsSupervised())
                    {
                        rpt = PrepareEventSupportedReportCmd(command);
                    }
                    else if (command[1] == COMMAND_CLASS_NOTIFICATION_V8.NOTIFICATION_SET.ID)
                    {
                        // COMMAND_CLASS_ALARM_V2.ALARM_SET.ID equals COMMAND_CLASS_NOTIFICATION_V8.NOTIFICATION_SET.ID
                        ResultForSv = HandleAlarmOrNotificationSetCmd(command, sendSrcNode);
                    }

                    if (rpt != null && IsAnsweringAllowed())
                    {
                        ApiOperation sendData = new SendDataExOperation(_network, sendDstNode, sendSrcNode, rpt, TxOptions, TxSecOptions, scheme, TxOptions2);
                        ou.SetNextActionItems(sendData);
                    }

                    CommandCallback(command, sendDstNode.EndPointId);
                }
            }
        }

        private byte[] PrepareAlarmV1Report(byte alarmType)
        {
            if (Version >= 1 && Version <= 8)
            {
                COMMAND_CLASS_ALARM.ALARM_REPORT rpt = new COMMAND_CLASS_ALARM.ALARM_REPORT() { };
                if (!NotificationSupportData.V1Alarm)
                {
                    rpt.alarmType = 0;
                    rpt.alarmLevel = 0;
                }
                else
                {
                    rpt.alarmType = alarmType;
                    rpt.alarmLevel = 0;
                }
                return rpt;
            }
            return null;
        }

        private byte[] PrepareAlarmV1ReportCmd(byte[] command)
        {
            if (Version >= 1 && Version <= 8)
            {
                COMMAND_CLASS_ALARM.ALARM_GET getCmd = command;
                return PrepareAlarmV1Report(getCmd.alarmType);
            }
            return null;
        }

        private byte[] PrepareAlarmV2Report(byte alarmType, byte zwaveAlarmType)
        {
            if (Version >= 2 && Version <= 8)
            {
                COMMAND_CLASS_ALARM_V2.ALARM_REPORT rpt = new COMMAND_CLASS_ALARM_V2.ALARM_REPORT() { };
                NotificationTypeData requestedNotification;

                // Table 88 (SDS13781 2020B), Required behavior when receiving Alarm Get, version 2
                if (zwaveAlarmType == 0x00)
                {
                    if (NotificationSupportData.V1Alarm)
                    {
                        // Simulate Zwave Alarm Type Support (y) = NO && V1 Alarm Type Support = YES for each V1 Alarm Type (x)
                        rpt.alarmType = alarmType;
                        rpt.alarmLevel = 0;
                        rpt.numberOfEventParameters = 0;
                        rpt.zwaveAlarmEvent = 0;
                        rpt.zwaveAlarmStatus = 0;
                        rpt.zwaveAlarmType = 0;
                        rpt.zensorNetSourceNodeId = 0;
                        return rpt;
                    }
                    return null;
                }
                if (zwaveAlarmType == 0xFF)
                {
                    // Simulate Zwave Alarm Type Support (y=0xFF)
                    requestedNotification = NotificationSupportData.Notifications.Find(type => (byte)type.NotificationType <= HighestV2AlarmType);
                }
                else
                {
                    requestedNotification = NotificationSupportData.Notifications.Find(type => (byte)type.NotificationType == zwaveAlarmType);
                }
                if (requestedNotification != null)
                {
                    // Table 90 (SDS13781 2020B), Push node responses to V2 Alarm Get (example)
                    rpt.alarmType = 0;
                    rpt.alarmLevel = 0;
                    rpt.zwaveAlarmStatus = (byte) requestedNotification.NotificationStatus; // 0x00 (UnsolicitedReportsDisabled) or 0xFF (UnsolicitedReportsEnabled)
                    rpt.zwaveAlarmType = (byte) requestedNotification.NotificationType;
                    rpt.zwaveAlarmEvent = 0xFE;                                             // 0xFE = Queue Idle state
                    rpt.zensorNetSourceNodeId = 0;
                    rpt.numberOfEventParameters = 0;
                    if (NotificationSupportData.IsPullNode)
                    {
                        rpt.zwaveAlarmStatus = 0x00;                                        // 0x00: Simulate empty queue (CC:0071.04.00.21.006)
                        rpt.zwaveAlarmEvent = 0xFE;                                         // 0xFE = Queue Idle state
                    }
                    return rpt;
                }
            }
            return null;
        }
        private byte[] PrepareAlarmV2ReportCmd(byte[] command)
        {
            if (Version >= 2 && Version <= 8)
            {
                COMMAND_CLASS_ALARM_V2.ALARM_GET getCmd = command;
                return PrepareAlarmV2Report(getCmd.alarmType, getCmd.zwaveAlarmType);
            }
            return null;
        }

        private byte[] PrepareNotificationV3Report(byte v1AlarmType, byte requestedType, byte requestedEvent)
        {
            if (Version >= 3 && Version <= 8)
            {
                COMMAND_CLASS_NOTIFICATION_V3.NOTIFICATION_REPORT rpt = new COMMAND_CLASS_NOTIFICATION_V3.NOTIFICATION_REPORT() { };
                NotificationTypeData requestedNotification;

                if (v1AlarmType != 0x00 && NotificationSupportData.V1Alarm)
                {
                    // Simulate V1 Alarm Type Support = YES for each V1 Alarm Type (x)
                    rpt.v1AlarmType = v1AlarmType;
                    rpt.v1AlarmLevel = 0;
                    rpt.notificationStatus = 0x00;
                    rpt.notificationType = 0x00;
                    rpt.mevent = 0x00;
                    rpt.properties1.eventParametersLength = 0;
                    rpt.properties1.sequence = 0;
                    return rpt;
                }
                if (requestedType == 0xFF)
                {
                    if (NotificationSupportData.IsPullNode)
                    {
                        if (NotificationSupportData.Notifications.Count == 0)
                        {
                            return null;
                        }
                        requestedType = (byte) NotificationSupportData.Notifications[0].NotificationType;   // CC:0071.03.04.11.007
                    }
                    else
                    {
                        if (NotificationSupportData.Notifications.Count == 0)
                        {
                            return null;
                        }
                        requestedType = (byte)NotificationSupportData.Notifications[0].NotificationType;    // CC:0071.03.04.12.002
                    }
                }
                requestedNotification = NotificationSupportData.Notifications.Find(type => (byte)type.NotificationType == requestedType);
                if (requestedNotification != null)
                {
                    rpt.v1AlarmType = 0;
                    rpt.v1AlarmLevel = 0;
                    rpt.notificationStatus = NotificationSupportData.IsPullNode ? (byte)0xFE : (byte)requestedNotification.NotificationStatus;
                    rpt.notificationType = requestedType;
                    if (NotificationSupportData.IsPullNode)
                    {
                        rpt.mevent = 0xFE;  // CC:0071.03.05.11.005 for Pull Nodes (0xFE = empty)
                    }
                    else
                    {
                        rpt.mevent = 0xFE;  // CC:0071.03.04.11.009 for unsupported events (Push Nodes)
                        if (requestedEvent != 0xFE) // Unknown event or UnsolicitedReport for status change
                        {
                            if (requestedNotification.EventSupportedList.Contains(requestedEvent))
                            {
                                rpt.mevent = requestedNotification.EventOrState;
                            }
                        }
                    }
                    rpt.properties1.eventParametersLength = 0;
                    if (requestedNotification.EventParameter != null)
                    {
                        rpt.properties1.eventParametersLength = (byte)requestedNotification.EventParameter.Length;
                        if (requestedNotification.EventParameter.Length > 0)
                        {
                            rpt.eventParameter = requestedNotification.EventParameter;
                        }
                    }
                    if (requestedNotification.SequenceNumberSupported)
                    {
                        rpt.properties1.sequence = 1;
                        rpt.sequenceNumber = requestedNotification.SequenceNumber;
                    }
                    else
                    {
                        rpt.properties1.sequence = 0;
                        rpt.sequenceNumber = ByteValue.Empty;   // omit sequenceNumber field if sequence flag is 0
                    }
                    return rpt;
                }
                return null; // CC:0071.03.04.11.005
            }
            return null;
        }
        private byte[] PrepareNotificationV3ReportCmd(byte[] command)
        {
            if (Version >= 3 && Version <= 8)
            {
                COMMAND_CLASS_NOTIFICATION_V3.NOTIFICATION_GET getCmd = command;
                return PrepareNotificationV3Report(getCmd.v1AlarmType, getCmd.notificationType, getCmd.mevent);
            }
            return null;
        }

        private byte[] PrepareAlarmV2OrNotificationSupportedReport()
        {
            if (Version >= 2 && Version <= 8)
            {
                COMMAND_CLASS_NOTIFICATION_V3.NOTIFICATION_SUPPORTED_REPORT rpt = new COMMAND_CLASS_NOTIFICATION_V3.NOTIFICATION_SUPPORTED_REPORT() { };
                List<byte> supportedNotificationTypes = new List<byte>();
                foreach (NotificationTypeData notif in NotificationSupportData.Notifications)
                {
                    supportedNotificationTypes.Add((byte) notif.NotificationType);
                }
                rpt.bitMask = CommandClassSupportUtils.CreateBitmaskFromList(supportedNotificationTypes, 0, true);
                rpt.properties1.numberOfBitMasks = (byte) rpt.bitMask.Count;
                rpt.properties1.v1Alarm = (byte) (NotificationSupportData.V1Alarm ? 0x01 : 0x00);
                return rpt;
            }
            return null;
        }

        private byte[] PrepareEventSupportedReport(NotificationTypeNames requestedTypeName)
        {
            if (Version >= 3 && Version <= 8)
            {
                COMMAND_CLASS_NOTIFICATION_V3.EVENT_SUPPORTED_REPORT rpt = new COMMAND_CLASS_NOTIFICATION_V3.EVENT_SUPPORTED_REPORT() { };
                NotificationTypeData requestedNotification = NotificationSupportData.Notifications.Find(type => type.NotificationType == requestedTypeName);
                if (requestedNotification != null)
                {
                    rpt.notificationType = (byte) requestedTypeName;
                    var advertisedEvents = new List<byte>(requestedNotification.EventSupportedList);
                    advertisedEvents.Remove(0x00); // Do not advertise special-purpose value 0x00 'Idle' (CC:0071.03.02.11.004)
                    advertisedEvents.Remove(0xFE); // Do not advertise special-purpose value 0xFE 'Unknown' (CC:0071.03.02.11.004)
                    rpt.bitMask = CommandClassSupportUtils.CreateBitmaskFromList(advertisedEvents, 0, false);
                    rpt.properties1.numberOfBitMasks = (byte) rpt.bitMask.Count;
                    return rpt;
                }
                rpt.notificationType = (byte) requestedTypeName;
                rpt.properties1.numberOfBitMasks = 0;
                rpt.bitMask = new List<byte> { };
                return rpt;
            }
            return null;
        }
        private byte[] PrepareEventSupportedReportCmd(byte[] command)
        {
            if (Version >= 3 && Version <= 8)
            {
                COMMAND_CLASS_NOTIFICATION_V3.EVENT_SUPPORTED_GET getCmd = command;
                NotificationTypeNames requestedTypeName = (NotificationTypeNames) (byte) getCmd.notificationType;
                return PrepareEventSupportedReport(requestedTypeName);
            }
            return null;
        }

        private SvResultNames HandleNotificationSet(NotificationTypeNames requestedNotificationTypeName, NotificationStatusNames newNotificationStatusName, NodeTag srcNode)
        {
            if (Version >= 1 && Version <= 8)
            {
                NotificationTypeData requestedNotification = NotificationSupportData.Notifications.Find(type => type.NotificationType == requestedNotificationTypeName);
                if (requestedNotification != null)
                {
                    if (NotificationSupportData.IsPullNode)
                    {
                        if (newNotificationStatusName == 0x00)
                        {
                            // CC:0071.05.11.009: 0x00 indicates that a persistent Notification for the specified
                            // Notification Type MUST be cleared in the receiving node's queue.
                            requestedNotification.NotificationStatus = newNotificationStatusName;
                            return SvResultNames.Successful;
                        }
                    }
                    else
                    {
                        if (newNotificationStatusName == NotificationStatusNames.UnsolicitedReportsDisabled
                         || newNotificationStatusName == NotificationStatusNames.UnsolicitedReportsEnabled)
                        {
                            if (requestedNotification.NotificationStatus != newNotificationStatusName)
                            {
                                requestedNotification.NotificationStatus = newNotificationStatusName;
                                if (ReportTypes.HasFlag(ReportTypes.OnStateChange))
                                {
                                    SendUnsolicitedReport(PrepareNotificationV3Report(0, (byte) requestedNotificationTypeName, 0xFE), srcNode);
                                }
                            }
                            return SvResultNames.Successful;
                        }
                    }
                }
            }
            return SvResultNames.Failed;
        }
        private SvResultNames HandleAlarmOrNotificationSetCmd(byte[] command, NodeTag srcNode)
        {
            if (Version >= 3 && Version <= 8)
            {
                COMMAND_CLASS_NOTIFICATION_V8.NOTIFICATION_SET setCmd = command;
                return HandleNotificationSet((NotificationTypeNames) (byte) setCmd.notificationType, (NotificationStatusNames) (byte) setCmd.notificationStatus, srcNode);
            }
            else if (Version >= 1 && Version <= 2)
            {
                COMMAND_CLASS_ALARM_V2.ALARM_SET setCmd = command;
                return HandleNotificationSet((NotificationTypeNames)(byte)setCmd.zwaveAlarmStatus, (NotificationStatusNames)(byte)setCmd.zwaveAlarmStatus, srcNode);
            }
            return SvResultNames.Failed;
        }

        public override void SupervisionCallback(COMMAND_CLASS_SUPERVISION.SUPERVISION_GET supervisionGet, 
                                                 COMMAND_CLASS_SUPERVISION.SUPERVISION_REPORT supervisionReport)
        {
            if (ResultForSv == SvResultNames.Undefined || supervisionGet.encapsulatedCommand[0] != CommandClassId)
            {
                supervisionReport.status = (byte) SvStatusNames.NoSupport;
                return;
            }

            supervisionReport.status = (byte) SvStatusNames.Fail;  // FAIL as default
            switch (supervisionGet.encapsulatedCommand[1])
            {
                case COMMAND_CLASS_NOTIFICATION_V8.NOTIFICATION_SET.ID:
                    if (ResultForSv == SvResultNames.Successful)
                    {
                        supervisionReport.status = (byte)SvStatusNames.Success;
                    }
                    break;
            }
            ResultForSv = SvResultNames.Undefined;
        }


        public override void UpdateSupportData(CommandClassSupportData data)
        {
            if (data is NotificationSupportData newData)
            {
                //if (NotificationSupportData.IsPullNode != newData.IsPullNode
                // || NotificationSupportData.V1Alarm != newData.V1Alarm)
                {
                    NotificationSupportData.IsPullNode = newData.IsPullNode;
                    NotificationSupportData.V1Alarm = newData.V1Alarm;
                }

                /*List<NotificationTypeData> notifsRemoved = NotificationSupportData.Notifications.FindAll(x => newData.Notifications.Find(y => y.NotificationType == x.NotificationType) == null);
                List<NotificationTypeData> notifsAdded   = newData.Notifications.FindAll(x => NotificationSupportData.Notifications.Find(y => y.NotificationType == x.NotificationType) == null);
                if (notifsAdded.Count > 0 || notifsRemoved.Count > 0)
                {
                    notifsRemoved.ForEach(x => NotificationSupportData.Notifications.Remove(x));
                    NotificationSupportData.Notifications.AddRange(notifsAdded);

                    if (ReportTypes.HasFlag(ReportTypes.OnCapabilityChange))
                    {
                        SendUnsolicitedReport(PrepareNotificationSupportedReport());
                    }
                }*/

                              
                bool isSupportChanged = false;

                List<byte[]> capabilityReports = new List<byte[]>();

                List<NotificationTypeData> notifsRemoved = NotificationSupportData.Notifications.FindAll(x => newData.Notifications.Find(y => y.NotificationType == x.NotificationType) == null);
                if (notifsRemoved.Count > 0)
                {
                    isSupportChanged = true;
                    notifsRemoved.ForEach(x => NotificationSupportData.Notifications.Remove(x));
                }

                foreach (NotificationTypeData newNotification in newData.Notifications)
                {
                    if (NotificationSupportData.Notifications.Find(x => x.NotificationType == newNotification.NotificationType) is NotificationTypeData currentNotification)
                    {
                        if (!CommandClassSupportUtils.ListElementsEqual(currentNotification.EventSupportedList, newNotification.EventSupportedList))
                        {
                            currentNotification.EventSupportedList = newNotification.EventSupportedList;
                            if (ReportTypes.HasFlag(ReportTypes.OnCapabilityChange))
                            {
                                capabilityReports.Add(PrepareEventSupportedReport(newNotification.NotificationType));
                            }
                        }
                        // Internals
                        if (currentNotification.SequenceNumber != newNotification.SequenceNumber
                            || currentNotification.EventOrState != newNotification.EventOrState
                            || Enumerable.SequenceEqual(currentNotification.EventParameter, newNotification.EventParameter) == false
                            || currentNotification.SequenceNumberSupported != newNotification.SequenceNumberSupported)
                        {
                            currentNotification.SequenceNumber = newNotification.SequenceNumber;
                            currentNotification.EventOrState = newNotification.EventOrState;
                            currentNotification.EventParameter = newNotification.EventParameter;
                            currentNotification.SequenceNumberSupported = newNotification.SequenceNumberSupported;
                        }
                        if (currentNotification.NotificationStatus != newNotification.NotificationStatus)
                        {
                            HandleNotificationSet(currentNotification.NotificationType, newNotification.NotificationStatus, NodeTag.Empty);
                        }
                    }
                    else
                    {
                        isSupportChanged = true;
                        NotificationSupportData.Notifications.Add(newNotification);
                        if (ReportTypes.HasFlag(ReportTypes.OnCapabilityChange))
                        {
                            capabilityReports.Add(PrepareEventSupportedReport(newNotification.NotificationType));
                        }
                    }

                    // Notification handles trigger flag within complete update bacause it triggers a report, not a notification
                    // Updates of event data is progressed no matter if this flag is set to true. This supports pull sensors, too.
                    if (newNotification.TriggerNotificationEvent)
                    {
                        SendUnsolicitedReport(PrepareNotificationV3Report(0, (byte)newNotification.NotificationType, newNotification.EventOrState), NodeTag.Empty);
                    }
                }

                if (isSupportChanged && ReportTypes.HasFlag(ReportTypes.OnCapabilityChange))
                {
                    SendUnsolicitedReport(PrepareAlarmV2OrNotificationSupportedReport(), NodeTag.Empty);
                }
                foreach (byte[] r in capabilityReports)
                {
                    SendUnsolicitedReport(r, NodeTag.Empty);
                }
                /*
                        PrepareAlarmV1Report(byte alarmType);
                        PrepareAlarmV2Report(byte alarmType, byte zwaveAlarmType);
                        PrepareNotificationReport(byte v1AlarmType, byte requestedType, byte requestedEvent);
                    done PrepareNotificationSupportedReport(void);
                    done PrepareEventSupportedReport(NotificationTypeNames requestedTypeName);
                    done HandleNotificationSet(NotificationTypeNames requestedNotificationTypeName, NotificationStatusNames newNotificationStatusName)
                */


                // safety mechanism: make sure that trigger flag is still false
                NotificationSupportData.Notifications.ForEach(x => x.TriggerNotificationEvent = false);

                SupportDelegates?.DeviceDataUpdate?.Invoke(this); // always inform (EDE) about current state
            }
        }
    }


    public class NotificationTypeData : INestedItem
    {
        public NotificationTypeNames NotificationType { get; set; }

        public NotificationStatusNames NotificationStatus { get; set; } = NotificationStatusNames.UnsolicitedReportsDisabled;

        #region Trigger Notification Event (EDE)
        [CustomDataParameterEventTrigger]
        public bool TriggerNotificationEvent { get; set; }
        public List<byte> EventSupportedList { get; set; } = new List<byte>();
        public byte EventOrState { get; set; } = 0x00;
        public byte[] EventParameter { get; set; } = new byte[] { };

        // Internals for Notification Report
        public bool SequenceNumberSupported { get; set; } = false;
        public byte SequenceNumber { get; set; } = 0x01;

        #endregion

        public NotificationTypeData(NotificationTypeNames notificationTypeName, NotificationStatusNames notificationStatusName, List<byte> eventsSupportedList)
        {
            NotificationType = notificationTypeName;
            NotificationStatus = notificationStatusName;
            EventSupportedList = new List<byte>();
            if (eventsSupportedList != null)
            {
                EventSupportedList = eventsSupportedList;
            }
        }

        // only used for EDE UI. see interface for usage notes.
        [JsonIgnore]
        public int NestedId
        {
            get => (int)NotificationType;
            set { }
        }

        public Type GetAvailableEventsEnumType()
        {
            return NotificationSupportUtils.GetNotificationEventsEnum(NotificationType) ??
                throw new Exception($"Unmapped Notification Type: {NotificationType}!");
        }
    }

    public class NotificationSupportData : CommandClassSupportData, INodeItem
    {
        // Internals accessible from TestCases or EDE

        // Notification Report
        // Supported Notifications: Internal Default: none
        [NestedControl(1, "Notification Types")]
        public List<NotificationTypeData> Notifications { get; set; } = new List<NotificationTypeData>();
        // Pull node functionality is not fully implemented (queue is empty always)
        //[CustomDataParameter(4, "Is Pull Node", CommandClassesImpl.UiControl.CheckBox, CommandClassesImpl.InputType.Boolean, EditType.Config)]
        public bool IsPullNode { get; set; } = false;

        // Notification Supported Report
        // Supported Notifications Bitmask: Will be generated from NotificationSupportData.Notifications at runtime.
        [CustomDataParameter(1, "V1 Alarm", CommandClassesImpl.UiControl.CheckBox, CommandClassesImpl.InputType.Boolean, EditType.Config)]
        public bool V1Alarm { get; set; } = false;

        [JsonIgnore]
        public IEnumerable<INestedItem> ChildItems => Notifications;

        // Test Cases MAY use this method to create a notification in NotificationSupportData.Notifications
        public NotificationTypeData AddNotificationType(NotificationTypeNames notificationTypeName, NotificationStatusNames notificationStatusName, List<byte> eventsSupported)
        {
            byte notificationType = (byte) notificationTypeName;
            if (Notifications.Find(type => type.NotificationType == notificationTypeName) == null)
            {
                NotificationTypeData obj = new NotificationTypeData(notificationTypeName, notificationStatusName, eventsSupported);
                Notifications.Add(obj);
                return obj;
            }

            return null;
        }
        public NotificationTypeData AddNotificationType(byte notificationType, NotificationStatusNames notificationStatusName, List<byte> eventsSupported) {
            return AddNotificationType((NotificationTypeNames) notificationType, notificationStatusName, eventsSupported);
        }

        // Test Cases MAY use this method to change a notification in NotificationSupportData.Notifications
        public NotificationTypeData UpdateNotification(NotificationTypeNames notificationTypeName, NotificationStatusNames notificationStatusName, List<byte> eventsSupported)
        {
            byte notificationType = (byte) notificationTypeName;
            if (Notifications.Find(type => type.NotificationType == notificationTypeName) is NotificationTypeData notification)
            {
                Notifications.Remove(notification);
                NotificationTypeData obj = new NotificationTypeData(notificationTypeName, notificationStatusName, eventsSupported);
                Notifications.Add(obj);
                return obj;
            }
            return null;
        }
    }

    /// <summary>
    /// Kinds of Notification events/states as listed in the Z-Wave Alliance registry 'Notification Command Class, List of Notifications'
    /// (zwa_notification_command_class_list_of_notifications.xml). The enums of the events/states carry them as [Category].
    /// </summary>
    public static class NotificationKind
    {
        /// <summary>An event only has a meaning in the moment it happens. 'State idle' does not apply.</summary>
        public const string Event = "event";

        /// <summary>A state of a state variable that returns to idle with the generic 'State idle' Notification.</summary>
        public const string StateWithIdle = "state with idle";

        /// <summary>A state of a state variable to which 'State idle' does not apply, e.g. 'Window/door is open'.</summary>
        public const string StateWithoutIdle = "state without idle";
    }

    /// <summary>
    /// The state variable of a Notification state as listed in the registry, e.g. 'Sensor status'.
    /// A 'State idle' Notification returns the whole state variable to idle.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    public class NotificationStateVariableAttribute : Attribute
    {
        public string Name { get; }

        public NotificationStateVariableAttribute(string name)
        {
            Name = name;
        }
    }

    public static class NotificationSupportUtils
    {
        /// <summary>
        /// Gets the kind of a Notification event/state from the [Category] of its enum member.
        /// </summary>
        /// <returns>A <see cref="NotificationKind"/> value, or null for 'State idle' (0x00), 'Unknown event/state' (0xFE) and unknown values</returns>
        public static string GetNotificationKind(NotificationTypeNames notificationType, byte eventState)
        {
            Type eventsEnum = GetNotificationEventsEnum(notificationType);
            if (eventsEnum == null || !Enum.IsDefined(eventsEnum, eventState))
            {
                return null;
            }

            FieldInfo field = eventsEnum.GetField(Enum.GetName(eventsEnum, eventState));
            return field.GetCustomAttribute<CategoryAttribute>()?.Category;
        }

        /// <summary>
        /// Gets the state variable of a Notification state, e.g. 'Sensor status' for {Smoke Alarm::Smoke detected}.
        /// </summary>
        /// <returns>The name of the state variable, or null for events and unknown values</returns>
        public static string GetNotificationStateVariable(NotificationTypeNames notificationType, byte eventState)
        {
            Type eventsEnum = GetNotificationEventsEnum(notificationType);
            if (eventsEnum == null || !Enum.IsDefined(eventsEnum, eventState))
            {
                return null;
            }

            FieldInfo field = eventsEnum.GetField(Enum.GetName(eventsEnum, eventState));
            return field.GetCustomAttribute<NotificationStateVariableAttribute>()?.Name;
        }

        /// <summary>
        /// Checks if the generic 'State idle' Notification applies to a Notification event/state.
        /// </summary>
        public static bool IsStateIdleApplicable(NotificationTypeNames notificationType, byte eventState)
        {
            return GetNotificationKind(notificationType, eventState) == NotificationKind.StateWithIdle;
        }

        /// <summary>
        /// Gets the enum that lists the events/states of a Notification Type, e.g. <see cref="NotificationSmokeAlarmEvents"/>.
        /// </summary>
        /// <returns>The enum type, or null for unknown Notification Types</returns>
        public static Type GetNotificationEventsEnum(NotificationTypeNames notificationType)
        {
            switch (notificationType)
            {
                case NotificationTypeNames.SmokeAlarm:
                    return typeof(NotificationSmokeAlarmEvents);
                case NotificationTypeNames.COAlarm:
                    return typeof(NotificationCOAlarmEvents);
                case NotificationTypeNames.CO2Alarm:
                    return typeof(NotificationCO2AlarmEvents);
                case NotificationTypeNames.HeatAlarm:
                    return typeof(NotificationHeatAlarmEvents);
                case NotificationTypeNames.WaterAlarm:
                    return typeof(NotificationWaterAlarmEvents);
                case NotificationTypeNames.AccessControl:
                    return typeof(NotificationAccessControlEvents);
                case NotificationTypeNames.HomeSecurity:
                    return typeof(NotificationHomeSecurityEvents);
                case NotificationTypeNames.PowerManagement:
                    return typeof(NotificationPowerManagementEvents);
                case NotificationTypeNames.System:
                    return typeof(NotificationSystemEvents);
                case NotificationTypeNames.EmergencyAlarm:
                    return typeof(NotificationEmergencyAlarmEvents);
                case NotificationTypeNames.Clock:
                    return typeof(NotificationClockEvents);
                case NotificationTypeNames.Appliance:
                    return typeof(NotificationApplianceEvents);
                case NotificationTypeNames.HomeHealth:
                    return typeof(NotificationHomeHealthEvents);
                case NotificationTypeNames.Siren:
                    return typeof(NotificationSirenEvents);
                case NotificationTypeNames.WaterValve:
                    return typeof(NotificationWaterValveEvents);
                case NotificationTypeNames.WeatherAlarm:
                    return typeof(NotificationWeatherAlarmEvents);
                case NotificationTypeNames.Irrigation:
                    return typeof(NotificationIrrigationEvents);
                case NotificationTypeNames.GasAlarm:
                    return typeof(NotificationGasAlarmEvents);
                case NotificationTypeNames.PestControl:
                    return typeof(NotificationPestControlEvents);
                case NotificationTypeNames.LightSensor:
                    return typeof(NotificationLightSensorEvents);
                case NotificationTypeNames.WaterQualityMonitoring:
                    return typeof(NotificationWaterQualityMonitoringEvents);
                case NotificationTypeNames.HomeMonitoring:
                    return typeof(NotificationHomeMonitoringEvents);
                default:
                    return null;
            }
        }
    }

    public enum NotificationTypeNames : byte
    {
        [Description("0x01 Smoke Alarm")]
        SmokeAlarm = 0x01,
        [Description("0x02 CO Alarm")]
        COAlarm = 0x02,
        [Description("0x03 CO2 Alarm")]
        CO2Alarm = 0x03,
        [Description("0x04 Heat Alarm")]
        HeatAlarm = 0x04,
        [Description("0x05 Water Alarm")]
        WaterAlarm = 0x05,
        [Description("0x06 Access Control")]
        AccessControl = 0x06,
        [Description("0x07 Home Security")]
        HomeSecurity = 0x07,
        [Description("0x08 Power Management")]
        PowerManagement = 0x08,
        [Description("0x09 System")]
        System = 0x09,
        [Description("0x0A Emergency Alarm")]
        EmergencyAlarm = 0x0A,
        [Description("0x0B Clock")]
        Clock = 0x0B,
        [Description("0x0C Appliance")]
        Appliance = 0x0C,
        [Description("0x0D Home Health")]
        HomeHealth = 0x0D,
        [Description("0x0E Siren")]
        Siren = 0x0E,
        [Description("0x0F Water Valve")]
        WaterValve = 0x0F,
        [Description("0x10 Weather Alarm")]
        WeatherAlarm = 0x10,
        [Description("0x11 Irrigation")]
        Irrigation = 0x11,
        [Description("0x12 Gas Alarm")]
        GasAlarm = 0x12,
        [Description("0x13 Pest Control")]
        PestControl = 0x13,
        [Description("0x14 Light Sensor")]
        LightSensor = 0x14,
        [Description("0x15 Water Quality Monitoring")]
        WaterQualityMonitoring = 0x15,
        [Description("0x16 Home Monitoring")]
        HomeMonitoring = 0x16,
    };

    public enum NotificationStatusNames : byte
    {
#if _PULLNODESUPPORT
        [Description("0x00 Report with notification from queue")]
        ReportWithNotificationFromQueue = 0x00,     // V2+ pull nodes only
        [Description("0x00 Report without notification from queue")]
        ReportWithoutNotificationFromQueue = 0xFE,  // V3+ pull nodes only
#endif
        [Description("0x00 Unsolicited Reports disabled")]
        UnsolicitedReportsDisabled = 0x00,          // V2+ push nodes only
        [Description("0xFF Unsolicited Reports enabled")]
        UnsolicitedReportsEnabled = 0xFF,           // V2+ push nodes only
    };

    #region Notification<Type>Events enums
    public enum NotificationSmokeAlarmEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Smoke detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        SmokeDetectedWithLocation = 0x01,
        [Description("0x02 Smoke detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        SmokeDetected = 0x02,
        [Description("0x03 Smoke alarm test [DEPRECATED]")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Alarm status")]
        SmokeAlarmTest = 0x03,
        [Description("0x06 Alarm silenced")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Alarm status")]
        AlarmSilenced = 0x06,
        [Description("0x04 Replacement required")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplacementRequired = 0x04,
        [Description("0x05 Replacement required, End-of-life")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplacementRequiredEndOfLife = 0x05,
        [Description("0x07 Maintenance required, planned periodic inspection")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Periodic inspection status")]
        MaintenanceRequiredPlannedPeriodicInspection = 0x07,
        [Description("0x08 Maintenance required, dust in device")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Dust in device status")]
        MaintenanceRequiredDustInDevice = 0x08,
        [Description("0x09 Smoke alarm self-test")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Test status")]
        SmokeAlarmSelfTest = 0x09,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationCOAlarmEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Carbon monoxide detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        CarbonMonoxideDetectedWithLocation = 0x01,
        [Description("0x02 Carbon monoxide detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        CarbonMonoxideDetected = 0x02,
        [Description("0x03 Carbon monoxide self-test")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Test status")]
        CarbonMonoxideSelfTest = 0x03,
        [Description("0x04 Replacement required")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplacementRequired = 0x04,
        [Description("0x05 Replacement required End-of-life")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplacementRequiredEndOfLife = 0x05,
        [Description("0x06 Alarm silenced")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Alarm status")]
        AlarmSilenced = 0x06,
        [Description("0x07 Maintenance required, planned periodic inspection")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Periodic inspection status")]
        MaintenanceRequiredPlannedPeriodicInspection = 0x07,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationCO2AlarmEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Carbon dioxide detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        CarbonDioxideDetectedWithLocation = 0x01,
        [Description("0x02 Carbon dioxide detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        CarbonDioxideDetected = 0x02,
        [Description("0x03 Carbon dioxide self-test")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Test status")]
        CarbonDioxideSelfTest = 0x03,
        [Description("0x04 Replacement required")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplacementRequired = 0x04,
        [Description("0x05 Replacement required, End-of-life")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplacementRequiredEndOfLife = 0x05,
        [Description("0x06 Alarm silenced")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Alarm status")]
        AlarmSilenced = 0x06,
        [Description("0x07 Maintenance required, planned periodic inspection")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Periodic inspection status")]
        MaintenanceRequiredPlannedPeriodicInspection = 0x07,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationHeatAlarmEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Overheat detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Heat sensor status")]
        OverheatDetectedWithLocation = 0x01,
        [Description("0x02 Overheat detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Heat sensor status")]
        OverheatDetected = 0x02,
        [Description("0x05 Underheat detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Heat sensor status")]
        UnderHeatDetectedWithLocation = 0x05,
        [Description("0x06 Underheat detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Heat sensor status")]
        UnderHeatDetected = 0x06,
        [Description("0x03 Rapid temperature rise (location provided)")]
        [Category(NotificationKind.Event)]
        RapidTemperatureRiseWithLocation = 0x03,
        [Description("0x04 Rapid temperature rise")]
        [Category(NotificationKind.Event)]
        RapidTemperatureRise = 0x04,
        [Description("0x0C Rapid temperature fall (location provided)")]
        [Category(NotificationKind.Event)]
        RapidTemperatureFallWithLocation = 0x0C,
        [Description("0x0D Rapid temperature fall")]
        [Category(NotificationKind.Event)]
        RapidTemperatureFall = 0x0D,
        [Description("0x07 Heat alarm test [DEPRECATED]")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Alarm status")]
        HeatAlarmTest = 0x07,
        [Description("0x09 Alarm silenced")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Alarm status")]
        AlarmSilenced = 0x09,
        [Description("0x08 Replacement required, End-of-life")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplacementRequiredEndOfLife = 0x08,
        [Description("0x0A Maintenance required, dust in device")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Dust in device status")]
        MaintenanceRequiredDustInDevice = 0x0A,
        [Description("0x0B Maintenance required, planned periodic inspection")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Periodic inspection status")]
        MaintenanceRequiredPlannedPeriodicInspection = 0x0B,
        [Description("0x0E Heat alarm self-test")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Test status")]
        HeatAlarmSelfTest = 0x0E,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationWaterAlarmEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Water leak detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        WaterLeakDetectedWithLocation = 0x01,
        [Description("0x02 Water leak detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        WaterLeakDetected = 0x02,
        [Description("0x03 Water level dropped (location provided)")]
        [Category(NotificationKind.Event)]
        WaterLevelDroppedWithLocation = 0x03,
        [Description("0x04 Water level dropped")]
        [Category(NotificationKind.Event)]
        WaterLevelDropped = 0x04,
        [Description("0x05 Replace water filter")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplaceWaterFilter = 0x05,
        [Description("0x06 Water flow alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Water flow alarm status")]
        WaterFlowAlarm = 0x06,
        [Description("0x07 Water pressure alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Water pressure alarm status")]
        WaterPressureAlarm = 0x07,
        [Description("0x08 Water temperature alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Water temperature alarm status")]
        WaterTemperatureAlarm = 0x08,
        [Description("0x09 Water level alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Water level alarm status")]
        WaterLevelAlarm = 0x09,
        [Description("0x0A Sump pump active")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Pump status")]
        SumpPumpActive = 0x0A,
        [Description("0x0B Sump pump failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Pump status")]
        SumpPumpFailure = 0x0B,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationAccessControlEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Manual lock operation")]
        [Category(NotificationKind.Event)]
        ManualLockOperation = 0x01,
        [Description("0x02 Manual unlock operation")]
        [Category(NotificationKind.Event)]
        ManualUnlockOperation = 0x02,
        [Description("0x03 RF lock operation")]
        [Category(NotificationKind.Event)]
        RfLockOperation = 0x03,
        [Description("0x04 RF unlock operation")]
        [Category(NotificationKind.Event)]
        RfUnlockOperation = 0x04,
        [Description("0x05 Keypad lock operation")]
        [Category(NotificationKind.Event)]
        KeypadLockOperation = 0x05,
        [Description("0x06 Keypad unlock operation")]
        [Category(NotificationKind.Event)]
        KeypadUnlockOperation = 0x06,
        [Description("0x07 Manual not fully locked operation")]
        [Category(NotificationKind.Event)]
        ManualNotFullyLockedOperation = 0x07,
        [Description("0x08 RF not fully locked operation")]
        [Category(NotificationKind.Event)]
        RfNotFullyLockedOperation = 0x08,
        [Description("0x09 Auto lock locked operation")]
        [Category(NotificationKind.Event)]
        AutoLockLockedOperation = 0x09,
        [Description("0x0A Auto lock not fully locked operation")]
        [Category(NotificationKind.Event)]
        AutoLockNotFullyLockedOperation = 0x0A,
        [Description("0x0B Lock jammed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Lock state")]
        LockJammed = 0x0B,
        [Description("0x0C All user codes deleted")]
        [Category(NotificationKind.Event)]
        AllUserCodesDeleted = 0x0C,
        [Description("0x0D Single user code deleted")]
        [Category(NotificationKind.Event)]
        SingleUserCodeDeleted = 0x0D,
        [Description("0x0E New user code added")]
        [Category(NotificationKind.Event)]
        NewUserCodeAdded = 0x0E,
        [Description("0x0F New user code not added due to duplicate code")]
        [Category(NotificationKind.Event)]
        NewUserCodeNotAddedDueToDuplicateCode = 0x0F,
        [Description("0x10 Keypad temporary disabled")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Keypad state")]
        KeypadTemporaryDisabled = 0x10,
        [Description("0x11 Keypad busy")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Keypad state")]
        KeypadBusy = 0x11,
        [Description("0x12 New program code entered")]
        [Category(NotificationKind.Event)]
        NewProgramCodeEntered = 0x12,
        [Description("0x13 Manually enter user access code exceeds code limit")]
        [Category(NotificationKind.Event)]
        ManuallyEnterUserAccesCodeExceedsCodeLimit = 0x13,
        [Description("0x14 Unlock by RF with invalid user code")]
        [Category(NotificationKind.Event)]
        UnlockByRfWithInvalidUserCode = 0x14,
        [Description("0x15 Locked by RF with invalid user code")]
        [Category(NotificationKind.Event)]
        LockedByRfWithInvalidUserCode = 0x15,
        [Description("0x16 Window / door is open")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Door state")]
        WindowOrDoorIsOpen = 0x16,
        [Description("0x17 Window / door is closed")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Door state")]
        WindowOrDoorIsClosed = 0x17,
        [Description("0x18 Window / door handle is open")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Door handle state")]
        WindowOrDoorHandleIsOpen = 0x18,
        [Description("0x19 Window / door handle is closed")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Door handle state")]
        WindowOrDoorHandleIsClosed = 0x19,
        [Description("0x20 Messaging User Code entered via keypad")]
        [Category(NotificationKind.Event)]
        MessagingUserCodeEnteredViaKeypad = 0x20,
        [Description("0x21 Lock operation with user code")]
        [Category(NotificationKind.Event)]
        LockOperationWithUserCode = 0x21,
        [Description("0x22 Unlock operation with user code")]
        [Category(NotificationKind.Event)]
        UnlockOperationWithUserCode = 0x22,
        [Description("0x23 Credential lock close operation")]
        [Category(NotificationKind.Event)]
        CredentialLockCloseOperation = 0x23,
        [Description("0x24 Credential unlock open operation")]
        [Category(NotificationKind.Event)]
        CredentialUnlockOpenOperation = 0x24,
        [Description("0x25 Aliro Access Granted")]
        [Category(NotificationKind.Event)]
        AliroAccessGranted = 0x25,
        [Description("0x26 Aliro Step-Up")]
        [Category(NotificationKind.Event)]
        AliroStepUp = 0x26,
        [Description("0x27 Aliro Transaction Failed")]
        [Category(NotificationKind.Event)]
        AliroTransactionFailed = 0x27,
        // 0x28 ... 0x2E have been obsoleted.
        //[Description("0x28 User modified [OBSOLETE]")]
        //UserModified = 0x28,
        //[Description("0x29 User deleted [OBSOLETE]")]
        //UserDeleted = 0x29,
        //[Description("0x2A User unchanged [OBSOLETE]")]
        //UserUnchanged = 0x2A,
        //[Description("0x2B Credential added [OBSOLETE]")]
        //CredentialAdded = 0x2B,
        //[Description("0x2C Credential modified [OBSOLETE]")]
        //CredentialModified = 0x2C,
        //[Description("0x2D Credential deleted [OBSOLETE]")]
        //CredentialDeleted = 0x2D,
        //[Description("0x2E Credential unchanged [OBSOLETE]")]
        //CredentialUnchanged = 0x2E,
        [Description("0x2F Valid credential access denied (User active state being set to occupied disabled)")]
        [Category(NotificationKind.Event)]
        ValidCredentialAccessDeniedDueToUserActiveStateBeingSetToOccupiedDisabled = 0x2F,
        [Description("0x30 Valid credential access denied (User Schedule being inactive)")]
        [Category(NotificationKind.Event)]
        ValidCredentialAccessDeniedDueToTheUserScheduleBeingInactive = 0x30,
        [Description("0x31 User access denied (Not enough credentials entered for rule)")]
        [Category(NotificationKind.Event)]
        UserAccessDeniedDueToNotEnoughCredentialsEnteredForTheUserCredentialRule = 0x31,
        [Description("0x32 Invalid credential used")]
        [Category(NotificationKind.Event)]
        InvalidCredentialUsedToAccessTheNode = 0x32,
        [Description("0x33 Non-access credential entered via local interface")]
        [Category(NotificationKind.Event)]
        NonAccessCredentialEnteredViaLocalInterface = 0x33,
        // 0x34 .. 0x3F are reserved
        [Description("0x40 Barrier performing initialization process")]
        [Category(NotificationKind.Event)]
        BarrierPerformingInitializationProcess = 0x40,
        [Description("0x41 Barrier operation force has been exceeded")]
        [Category(NotificationKind.Event)]
        BarrierOperationForceHasBeenExceeded = 0x41,
        [Description("0x42 Barrier motor has exceeded manufacturers operational time limit")]
        [Category(NotificationKind.Event)]
        BarrierMotorHasExceededManufacturersOperationalTimeLimit = 0x42,
        [Description("0x43 Barrier operation has exceeded physical mechanical limits")]
        [Category(NotificationKind.Event)]
        BarrierOperationHasExceededPhysicalMechanicalLimits = 0x43,
        [Description("0x44 Barrier unable to perform requested operation due to UL requirements")]
        [Category(NotificationKind.Event)]
        BarrierUnableToPerformRequestedOperationDueToULRequirements = 0x44,
        [Description("0x45 Barrier unattended operation has been disabled per UL requirements")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Barrier UL disabling status")]
        BarrierUnattendedOperationHasBeenDisabledPerULRequirements = 0x45,
        [Description("0x46 Barrier failed to perform requested operation (device malfunction)")]
        [Category(NotificationKind.Event)]
        BarrierFailedToPerformRequestedOperation_DeviceMalfunction = 0x46,
        [Description("0x47 Barrier vacation mode")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Barrier vacation mode status")]
        BarrierVacationMode = 0x47,
        [Description("0x48 Barrier safety beam obstacle")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Barrier Safety beam obstacle status")]
        BarrierSafetyBeamObstacle = 0x48,
        [Description("0x49 Barrier sensor not detected (supervision error)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Barrier sensor status")]
        BarrierSensorNotDetected_SupervisoryError = 0x49,
        [Description("0x4A Barrier sensor low battery warning")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Barrier Battery status")]
        BarrierSensorLowBatteryWarning = 0x4A,
        [Description("0x4B Barrier detected short in wall station wires")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Barrier short-circuit status")]
        BarrierDetectedShortInWallStationWires = 0x4B,
        [Description("0x4C Barrier associated with non Z-Wave remote control")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Barrier control status")]
        BarrierAssociatedWithNonZWaveRemoteControl = 0x4C,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationHomeSecurityEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Intrusion detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        IntrusionWithLocation = 0x01,
        [Description("0x02 Intrusion detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sensor status")]
        Intrusion = 0x02,
        [Description("0x03 Tampering, product cover removed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Cover status")]
        Tampering_ProductCoverRemoved = 0x03,
        [Description("0x04 Tampering, invalid code")]
        [Category(NotificationKind.Event)]
        Tampering_InvalidCode = 0x04,
        [Description("0x05 Glass breakage (location provided)")]
        [Category(NotificationKind.Event)]
        GlassBreakageWithLocation = 0x05,
        [Description("0x06 Glass breakage")]
        [Category(NotificationKind.Event)]
        GlassBreakage = 0x06,
        [Description("0x07 Motion detection (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Motion sensor status")]
        MotionDetectionWithLocation = 0x07,
        [Description("0x08 Motion detection")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Motion sensor status")]
        MotionDetection = 0x08,
        [Description("0x09 Tampering, product moved")]
        [Category(NotificationKind.Event)]
        TamperingProductMoved = 0x09,
        [Description("0x0A Impact detected")]
        [Category(NotificationKind.Event)]
        ImpactDetected = 0x0A,
        [Description("0x0B Magnetic field interference detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Magnetic interference status")]
        MagneticFieldInterferenceDetected = 0x0B,
        [Description("0x0C RF jamming detected")]
        [Category(NotificationKind.Event)]
        RfJammingDetected = 0x0C,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationPowerManagementEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Power applied")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Power status")]
        PowerHasBeenApplied = 0x01,
        [Description("0x02 AC mains disconnected")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Mains status")]
        ACmainsDisconnected = 0x02,
        [Description("0x03 AC mains reconnected")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Mains status")]
        ACmainsReconnected = 0x03,
        [Description("0x04 Surge detected")]
        [Category(NotificationKind.Event)]
        SurgeDetected = 0x04,
        [Description("0x05 Voltage drop / drift")]
        [Category(NotificationKind.Event)]
        VoltageDropOrDrift = 0x05,
        [Description("0x06 Over-current detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Over-current status")]
        OverCurrentDetected = 0x06,
        [Description("0x07 Over-voltage detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Over-voltage status")]
        OverVoltageDetected = 0x07,
        [Description("0x08 Over-load detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Over-load status")]
        OverloadDetected = 0x08,
        [Description("0x09 Load error")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Load error status")]
        LoadError = 0x09,
        [Description("0x0A Replace battery soon")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Battery maintenance status")]
        ReplaceBatterySoon = 0x0A,
        [Description("0x0B Replace battery now")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Battery maintenance status")]
        ReplaceBatteryNow = 0x0B,
        [Description("0x0C Battery is charging")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Battery load status")]
        BatteryIsCharging = 0x0C,
        [Description("0x0D Battery is fully charged")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Battery level status")]
        BatteryIsFullyCharged = 0x0D,
        [Description("0x0E Charge battery soon")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Battery level status")]
        ChargeBatterySoon = 0x0E,
        [Description("0x0F Charge battery now")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Battery level status")]
        ChargeBatteryNow = 0x0F,
        [Description("0x10 Backup battery is low")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Backup battery level status")]
        BackupBatteryIsLow = 0x10,
        [Description("0x11 Battery fluid is low")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Battery maintenance status")]
        BatteryFluidIsLow = 0x11,
        [Description("0x12 Backup battery disconnected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Backup battery level status")]
        BackupBatteryDisconnected = 0x12,
        [Description("0x13 DC Jack Connected")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("DC Jack Status")]
        DCJackConnected = 0x13,
        [Description("0x14 DC Jack Disconnected")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("DC Jack Status")]
        DCJackDisconnected = 0x14,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationSystemEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 System hardware failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("HW status")]
        SystemHardwareFailure = 0x01,
        [Description("0x03 System hardware failure (code provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("HW status")]
        SystemHardwareFailure_CodeProvided = 0x03,
        [Description("0x02 System software failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("SW status")]
        SystemSoftwareFailure = 0x02,
        [Description("0x04 System software failure (code provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("SW status")]
        SystemSoftwareFailure_CodeProvided = 0x04,
        [Description("0x05 Heartbeat")]
        [Category(NotificationKind.Event)]
        Heartbeat = 0x05,
        [Description("0x06 Tampering, product cover removed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Cover status")]
        Tampering_ProductCoverRemoved = 0x06,
        [Description("0x07 Emergency shutoff")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Emergency shutoff status")]
        EmergencyShutoff = 0x07,
        [Description("0x09 Digital input high state")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Digital input state")]
        DigitalInputHighState = 0x09,
        [Description("0x0A Digital input low state")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Digital input state")]
        DigitalInputLowState = 0x0A,
        [Description("0x0B Digital input open")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Digital input state")]
        DigitalInputOpen = 0x0B,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationEmergencyAlarmEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Contact police")]
        [Category(NotificationKind.Event)]
        ContactPolice = 0x01,
        [Description("0x02 Contact fire service")]
        [Category(NotificationKind.Event)]
        ContactFireService = 0x02,
        [Description("0x03 Contact medical service")]
        [Category(NotificationKind.Event)]
        ContactMedicalService = 0x03,
        [Description("0x04 Panic alert")]
        [Category(NotificationKind.Event)]
        PanicAlert = 0x04,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationClockEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Wake up alert")]
        [Category(NotificationKind.Event)]
        WakeUpAlert = 0x01,
        [Description("0x02 Timer ended")]
        [Category(NotificationKind.Event)]
        TimerEnded = 0x02,
        [Description("0x03 Time remaining")]
        [Category(NotificationKind.Event)]
        TimeRemaining = 0x03,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationApplianceEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Program started")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Program status")]
        ProgramStarted = 0x01,
        [Description("0x02 Program in progress")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Program status")]
        ProgramInProgress = 0x02,
        [Description("0x03 Program completed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Program status")]
        ProgramCompleted = 0x03,
        [Description("0x04 Replace main filter")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplaceMainFilter = 0x04,
        [Description("0x06 Supplying water")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Appliance status")]
        SupplyingWater = 0x06,
        [Description("0x08 Boiling")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Appliance status")]
        Boiling = 0x08,
        [Description("0x0A Washing")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Appliance status")]
        Washing = 0x0A,
        [Description("0x0C Rinsing")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Appliance status")]
        Rinsing = 0x0C,
        [Description("0x0E Draining")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Appliance status")]
        Draining = 0x0E,
        [Description("0x10 Spinning")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Appliance status")]
        Spinning = 0x10,
        [Description("0x12 Drying")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Appliance status")]
        Drying = 0x12,
        [Description("0x05 Failure to set target temperature")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Target temperature failure status")]
        FailureToSetTargetTemperature = 0x05,
        [Description("0x07 Water supply failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Water supply failure status")]
        WaterSupplyFailure = 0x07,
        [Description("0x09 Boiling failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Boiling failure status")]
        BoilingFailure = 0x09,
        [Description("0x0B Washing failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Washing failure status")]
        WashingFailure = 0x0B,
        [Description("0x0D Rinsing failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Rinsing failure status")]
        RinsingFailure = 0x0D,
        [Description("0x0F Draining failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Draining failure status")]
        DrainingFailure = 0x0F,
        [Description("0x11 Spinning failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Spinning failure status")]
        SpinningFailure = 0x11,
        [Description("0x13 Drying failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Drying failure status")]
        DryingFailure = 0x13,
        [Description("0x14 Fan failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Fan failure status")]
        FanFailure = 0x14,
        [Description("0x15 Compressor failure")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Compressor failure status")]
        CompressorFailure = 0x15,
        [Description("0x16 Safety Interlock Engaged")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Safety Interlock Status")]
        SafetyInterlockEngaged = 0x16,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationHomeHealthEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Leaving bed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Position status")]
        LeavingBed = 0x01,
        [Description("0x02 Sitting on bed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Position status")]
        SittingOnBed = 0x02,
        [Description("0x03 Lying on bed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Position status")]
        LyingOnBed = 0x03,
        [Description("0x05 Sitting on bed edge")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Position status")]
        SittingOnBedEdge = 0x05,
        [Description("0x04 Posture changed")]
        [Category(NotificationKind.Event)]
        PostureChanged = 0x04,
        [Description("0x06 Volatile organic compound level")]
        [Category(NotificationKind.Event)]
        VolatileOrganicCompoundLevel = 0x06,
        [Description("0x07 Sleep apnea detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sleep apnea status")]
        SleepApneaDetected = 0x07,
        [Description("0x08 Sleep stage 0 detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sleep stage status")]
        SleepStage0Detected_Dreaming_REM = 0x08,
        [Description("0x09 Sleep stage 1 detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sleep stage status")]
        SleepStage1Detected_LightSleep_nonREM1 = 0x09,
        [Description("0x0A Sleep stage 2 detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sleep stage status")]
        SleepStage2Detected_MediumSleep_nonREM2 = 0x0A,
        [Description("0x0B Sleep stage 3 detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Sleep stage status")]
        SleepStage3Detected_DeepSleep_nonREM3 = 0x0B,
        [Description("0x0C Fall detected")]
        [Category(NotificationKind.Event)]
        FallDetected = 0x0C,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationSirenEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Siren active")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Siren status")]
        SirenActive = 0x01,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationWaterValveEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Valve operation")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Valve operation status")]
        ValveOperation = 0x01,
        [Description("0x02 Main valve operation")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Main valve operation status")]
        MainValveOperation = 0x02,
        [Description("0x03 Valve short circuit")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Valve short circuit status")]
        ValveShortCircuit = 0x03,
        [Description("0x04 Main valve short circuit")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Main valve short circuit status")]
        MainValveShortCircuit = 0x04,
        [Description("0x05 Valve current alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Valve current alarm status")]
        ValveCurrentAlarm = 0x05,
        [Description("0x06 Main valve current alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Main valve current alarm status")]
        MainValveCurrentAlarm = 0x06,
        [Description("0x07 Valve jammed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Water jammed status")]
        ValveJammed = 0x07,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationWeatherAlarmEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Rain alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Rain alarm status")]
        RainAlarm = 0x01,
        [Description("0x02 Moisture alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Moisture alarm status")]
        MoistureAlarm = 0x02,
        [Description("0x03 Freeze alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Freeze alarm status")]
        FreezeAlarm = 0x03,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationIrrigationEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Schedule started")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Schedule (id) status")]
        ScheduleStarted = 0x01,
        [Description("0x02 Schedule finished")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Schedule (id) status")]
        ScheduleFinished = 0x02,
        [Description("0x03 Valve table run started")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Valve run status")]
        ValveTableRunStarted = 0x03,
        [Description("0x04 Valve table run finished")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Valve run status")]
        ValveTableRunFinished = 0x04,
        [Description("0x05 Device is not configured")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Device configuration status")]
        DeviceIsNotConfigured = 0x05,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationGasAlarmEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Combustible gas detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Combustible gas status")]
        CombustibleGasDetectedWithLocation = 0x01,
        [Description("0x02 Combustible gas detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Combustible gas status")]
        CombustibleGasDetected = 0x02,
        [Description("0x03 Toxic gas detected (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Toxic gas status")]
        ToxicGasDetectedWithLocation = 0x03,
        [Description("0x04 Toxic gas detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Toxic gas status")]
        ToxicGasDetected = 0x04,
        [Description("0x05 Gas alarm test [DEPRECATED]")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Alarm status")]
        GasAlarmTest = 0x05,
        [Description("0x06 Replacement required")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Maintenance status")]
        ReplacementRequired = 0x06,
        [Description("0x07 Gas alarm self-test")]
        [Category(NotificationKind.StateWithoutIdle), NotificationStateVariable("Test status")]
        GasAlarmSelfTest = 0x07,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationPestControlEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Trap armed (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Trap status")]
        TrapArmedWithLocation = 0x01,
        [Description("0x02 Trap armed")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Trap status")]
        TrapArmed = 0x02,
        [Description("0x03 Trap rearm required (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Trap status")]
        TrapRearmRequiredWithLocation = 0x03,
        [Description("0x04 Trap rearm required")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Trap status")]
        TrapRearmRequired = 0x04,
        [Description("0x05 Pest detected (location provided)")]
        [Category(NotificationKind.Event)]
        PestDetectedWithLocation = 0x05,
        [Description("0x06 Pest detected")]
        [Category(NotificationKind.Event)]
        PestDetected = 0x06,
        [Description("0x07 Pest exterminated (location provided)")]
        [Category(NotificationKind.Event)]
        PestExterminatedWithLocation = 0x07,
        [Description("0x08 Pest exterminated")]
        [Category(NotificationKind.Event)]
        PestExterminated = 0x08,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationLightSensorEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Light detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Light detection status")]
        LightDetected = 0x01,
        [Description("0x02 Light color transition detected")]
        [Category(NotificationKind.Event)]
        LightColorTransitionDetected = 0x02,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationWaterQualityMonitoringEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Chlorine alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Chlorine alarm status")]
        ChlorineAlarm = 0x01,
        [Description("0x02 Acidity (pH) alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Acidity (pH) status")]
        Acidity_pH_Alarm = 0x02,
        [Description("0x03 Water Oxidation alarm")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Water Oxidation alarm status")]
        WaterOxidationAlarm = 0x03,
        [Description("0x04 Chlorine empty")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Chlorine Sensor status")]
        ChlorineEmpty = 0x04,
        [Description("0x05 Acidity (pH) empty")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Acidity (pH) Sensor status")]
        Acidity_pH_Empty = 0x05,
        [Description("0x06 Waterflow measuring station shortage detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Waterflow measuring station sensor")]
        WaterflowMeasuringStationShortageDetected = 0x06,
        [Description("0x07 Waterflow clear water shortage detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Waterflow clear water sensor")]
        WaterflowClearWaterShortageDetected = 0x07,
        [Description("0x08 Disinfection system error detected")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Disinfection system status")]
        DisinfectionSystemErrorDetected = 0x08,
        [Description("0x09 Filter cleaning ongoing")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Filter cleaning status")]
        FilterCleaningOngoing = 0x09,
        [Description("0x0A Heating operation ongoing")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Heating status")]
        HeatingOperationOngoing = 0x0A,
        [Description("0x0B Filter pump operation ongoing")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Filter pump status")]
        FilterPumpOperationOngoing = 0x0B,
        [Description("0x0C Freshwater operation ongoing")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Freshwater flow status")]
        FreshwaterOperationOngoing = 0x0C,
        [Description("0x0D Dry protection operation active")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Dry protection status")]
        DryProtectionOperationActive = 0x0D,
        [Description("0x0E Water tank is empty")]
        [Category(NotificationKind.Event)]
        WaterTankIsEmpty = 0x0E,
        [Description("0x0F Water tank level is unknown")]
        [Category(NotificationKind.Event)]
        WaterTankLevelIsUnknown = 0x0F,
        [Description("0x10 Water tank is full")]
        [Category(NotificationKind.Event)]
        WaterTankIsFull = 0x10,
        [Description("0x11 Collective disorder")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Collective disorder status")]
        CollectiveDisorder = 0x11,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }

    public enum NotificationHomeMonitoringEvents : byte
    {
        [Description("0x00 Idle")]
        StateIdle = 0x00,
        [Description("0x01 Home occupied (location provided)")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Home occupancy status")]
        HomeOccupiedWithLocation = 0x01,
        [Description("0x02 Home occupied")]
        [Category(NotificationKind.StateWithIdle), NotificationStateVariable("Home occupancy status")]
        HomeOccupied = 0x02,
        [Description("0xFE Unknown event")]
        UnknownEvent = 0xFE
    }
    #endregion // Notification<Type>Events enums
}
