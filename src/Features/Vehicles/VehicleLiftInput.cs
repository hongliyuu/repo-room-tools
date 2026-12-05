using System;
using System.Collections.Generic;
using BepInEx;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using RoomTools.Features.Players;
using RoomTools.Game;
using UnityEngine;

namespace RoomTools.Features.Vehicles;

internal sealed class VehicleLiftInput : IDisposable
{
    private const byte EventCode = 174;
    private const string Protocol = "hongliyuu.roomtools.vehicleLift.1";
    private const float SendInterval = 0.12f;
    private const float ReceiveInterval = 0.08f;
    private const float InputTimeout = 0.6f;
    private readonly VehicleRules rules;
    private readonly LoadBalancingClient client = PhotonNetwork.NetworkingClient;
    private readonly Dictionary<int, (Room Room, ItemVehicle Vehicle, int Direction, float Expires)> remote = new();
    private readonly Dictionary<int, float> nextReceive = new();
    private Room? observedRoom;
    private ItemVehicle? localVehicle;
    private int localDirection;
    private int sentVehicle;
    private int sentDirection;
    private int sentHost;
    private float nextSend;

    internal VehicleLiftInput(VehicleRules rules) => this.rules = rules;

    internal void Install() => client.EventReceived += Receive;

    public void Dispose() => client.EventReceived -= Receive;

    internal void Read(bool canRead)
    {
        TrackRoom();
        localVehicle = null;
        localDirection = 0;
        var room = RoomControls.CurrentRoom;
        bool localAuthority = room == null || room == RoomControls.HostRoom;
        if (canRead && rules.Available && SceneItems.CanRead && (!localAuthority || rules.DrivingLift.Value))
        {
            var input = UnityInput.Current;
            bool rise = input.GetKey(KeyCode.Space);
            bool descend = input.GetKey(KeyCode.LeftControl) || input.GetKey(KeyCode.RightControl);
            if (rise != descend)
            {
                var player = SemiFunc.PlayerAvatarLocal();
                var vehicle = ItemVehicle.GetVehicleForPlayer(player);
                if (player && vehicle && Driver(vehicle) == player)
                {
                    localVehicle = vehicle;
                    localDirection = rise ? 1 : -1;
                }
            }
        }

        if (localAuthority || room == null)
        {
            sentVehicle = sentDirection = sentHost = 0;
            return;
        }

        var view = localVehicle ? localVehicle.GetComponent<PhotonView>() : null;
        int vehicleId = view ? view.ViewID : 0;
        int host = room.MasterClientId;
        float now = Time.unscaledTime;
        int direction = vehicleId > 0 ? localDirection : 0;
        if (direction == 0 && (sentDirection == 0 || host != sentHost))
        {
            sentVehicle = sentDirection = sentHost = 0;
            return;
        }
        if (direction != 0 && direction == sentDirection && vehicleId == sentVehicle && host == sentHost && now < nextSend)
            return;
        if (!PhotonNetwork.RaiseEvent(EventCode, new object[] { Protocol, vehicleId > 0 ? vehicleId : sentVehicle, direction },
            new RaiseEventOptions { Receivers = ReceiverGroup.MasterClient }, SendOptions.SendReliable))
            return;
        sentVehicle = vehicleId;
        sentDirection = direction;
        sentHost = host;
        nextSend = now + SendInterval;
    }

    // 调用方已校验房主权限、场景和驾驶席。远端输入还必须属于当前房间和车辆。
    internal int DirectionFor(ItemVehicle vehicle, PlayerAvatar driver)
    {
        if (vehicle == localVehicle && driver == SemiFunc.PlayerAvatarLocal())
            return localDirection;
        if (!driver.photonView || !remote.TryGetValue(driver.photonView.OwnerActorNr, out var input)
            || input.Vehicle != vehicle || Time.unscaledTime >= input.Expires || input.Room != RoomControls.HostRoom)
            return 0;
        return input.Room.GetPlayer(driver.photonView.OwnerActorNr, false) is { IsInactive: false } ? input.Direction : 0;
    }

    private void Receive(EventData data)
    {
        if (data.Code != EventCode)
            return;
        TrackRoom();
        if (data.CustomData is not object[] { Length: 3 } message
            || message[0] is not string protocol || protocol != Protocol
            || message[1] is not int vehicleId || vehicleId <= 0 || message[2] is not int direction || direction is < -1 or > 1
            || RoomControls.HostRoom is not { } room || !rules.CanLift
            || room.GetPlayer(data.Sender, false) is not { IsInactive: false, IsLocal: false })
            return;
        float now = Time.unscaledTime;
        if (nextReceive.GetValueOrDefault(data.Sender) > now)
            return;
        nextReceive[data.Sender] = now + ReceiveInterval;
        var view = PhotonView.Find(vehicleId);
        if (!view || !view.TryGetComponent<ItemVehicle>(out var vehicle))
            return;
        var driver = Driver(vehicle);
        if (!driver || !driver.photonView || driver.photonView.OwnerActorNr != data.Sender)
            return;
        if (direction == 0)
            remote.Remove(data.Sender);
        else
            remote[data.Sender] = (room, vehicle, direction, now + InputTimeout);
    }

    private void TrackRoom()
    {
        var current = RoomControls.CurrentRoom;
        if (ReferenceEquals(observedRoom, current))
            return;
        observedRoom = current;
        remote.Clear();
        nextReceive.Clear();
    }

    internal void Reset()
    {
        localVehicle = null;
        localDirection = sentVehicle = sentDirection = sentHost = 0;
        remote.Clear();
        nextReceive.Clear();
        observedRoom = RoomControls.CurrentRoom;
    }

    // 客机输入与房主物理步共用驾驶席和存活判定。
    internal static PlayerAvatar? Driver(ItemVehicle vehicle)
    {
        var driver = vehicle.isActiveAndEnabled && vehicle.seats is { Length: > 0 } seats ? seats[0].seatedPlayer : null;
        return driver && PlayerRoster.GetLife(driver) == PlayerLife.Alive ? driver : null;
    }
}
