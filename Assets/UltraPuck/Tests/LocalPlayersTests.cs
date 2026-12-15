using NUnit.Framework;
using UltraPuck.Game;
using UnityEngine.InputSystem;

namespace UltraPuck.Tests
{
    /// <summary>Controllers dropping out and coming back: everyone ends up with their own player again.</summary>
    public class LocalPlayersTests
    {
        private readonly System.Collections.Generic.List<InputDevice> _made = new System.Collections.Generic.List<InputDevice>();
        private bool _shared;

        [SetUp] public void Before() { _shared = Settings.SharedControls; Settings.SharedControls = false; }
        [TearDown]
        public void After()
        {
            Settings.SharedControls = _shared;
            foreach (var d in _made) if (d.added) InputSystem.RemoveDevice(d);
            _made.Clear();
        }

        private Gamepad Pad(string name) { var g = InputSystem.AddDevice<Gamepad>(name); _made.Add(g); return g; }
        private T Own<T>(T d) where T : InputDevice { _made.Add(d); return d; }

        private static LocalPlayers Playing(params InputDevice[] devices)
        {
            var l = new LocalPlayers();
            for (var k = 0; k < devices.Length; k++) l.Slots.Add(new LocalPlayers.Slot { Device = devices[k], Name = "P" + (k + 1) });
            return l;
        }

        /// <summary>One of three dies, and the other two come back as new ones (as Steam Input does): each can reach its own player.</summary>
        [Test]
        public void ThoseStillConnectedGetTheirOwnPlayersBack()
        {
            Gamepad a = Pad("A"), b = Pad("B"), c = Pad("C");
            var l = Playing(a, b, c);
            foreach (var d in new[] { a, b, c }) InputSystem.RemoveDevice(d);
            Gamepad b2 = Pad("B2"), c2 = Pad("C2");
            l.DeviceAdded(b2); l.DeviceAdded(c2);

            Assert.IsTrue(l.TakeBack(b2));
            Assert.AreSame(b2, l.Slots[0].Device, "a guess: the first one waiting");
            Assert.IsTrue(l.Guessing);
            Assert.IsTrue(l.PassOn(b2));
            Assert.AreSame(b2, l.Slots[1].Device, "passed on to its own player");
            Assert.AreSame(a, l.Slots[0].Device, "P1 waits for their own controller again");
            Assert.IsTrue(LocalPlayers.Waiting(l.Slots[0]));

            Assert.IsTrue(l.TakeBack(c2));
            for (var k = 0; k < 3 && l.Slots[2].Device != c2; k++) Assert.IsTrue(l.PassOn(c2));
            Assert.AreSame(c2, l.Slots[2].Device);
            Assert.AreSame(b2, l.Slots[1].Device, "P2 still has theirs");
            Assert.IsTrue(LocalPlayers.Waiting(l.Slots[0]), "only the dead controller's player is waiting");
        }

        /// <summary>Both came back crossed over, so nobody is waiting: passing one on swaps them.</summary>
        [Test]
        public void TwoCrossedControllersSwap()
        {
            Gamepad a = Pad("A"), b = Pad("B");
            var l = Playing(a, b);
            InputSystem.RemoveDevice(a); InputSystem.RemoveDevice(b);
            Gamepad a2 = Pad("A2"), b2 = Pad("B2");
            l.TakeBack(b2); l.TakeBack(a2);
            Assert.AreSame(b2, l.Slots[0].Device); Assert.AreSame(a2, l.Slots[1].Device);
            Assert.IsTrue(l.PassOn(a2));
            Assert.AreSame(a2, l.Slots[0].Device); Assert.AreSame(b2, l.Slots[1].Device);
        }

        /// <summary>One controller dropping out and coming back is no guess: View / Select stays what it always is.</summary>
        [Test]
        public void OneControllerComingBackIsNotAGuess()
        {
            Gamepad a = Pad("A"), b = Pad("B");
            var l = Playing(a, b);
            InputSystem.RemoveDevice(b);
            var b2 = Pad("B2");
            Assert.IsTrue(l.TakeBack(b2));
            Assert.AreSame(b2, l.Slots[1].Device);
            Assert.AreSame(a, l.Slots[0].Device, "the one still connected keeps its player");
            Assert.IsFalse(l.Guessing);
            Assert.IsFalse(l.PassOn(b2)); Assert.IsFalse(l.PassOn(a));
        }

        /// <summary>Unity takes a returning controller for the wrong one of two alike: it can still be passed on.</summary>
        [Test]
        public void AControllerUnityMixedUpCanBePassedOn()
        {
            Gamepad a = Pad("A"), b = Pad("B");
            var l = Playing(a, b);
            InputSystem.RemoveDevice(a); InputSystem.RemoveDevice(b);
            InputSystem.AddDevice(a); // (really P2's)
            l.DeviceAdded(a);
            Assert.IsTrue(l.PassOn(a));
            Assert.AreSame(a, l.Slots[1].Device);
            Assert.IsTrue(LocalPlayers.Waiting(l.Slots[0]));
            InputSystem.AddDevice(b); // (P1's)
            l.DeviceAdded(b);
            Assert.AreSame(b, l.Slots[0].Device);
            Assert.IsFalse(LocalPlayers.Waiting(l.Slots[0]));
        }

        /// <summary>Player 1 on the keyboard doesn't get the controller another player is waiting for.</summary>
        [Test]
        public void TheKeyboardPlayerDoesNotTakeAReturningController()
        {
            Settings.SharedControls = true;
            var kb = Own(InputSystem.AddDevice<Keyboard>("Keys"));
            var b = Pad("B");
            var l = Playing(kb, b);
            InputSystem.RemoveDevice(b);
            var b2 = Pad("B2");
            l.DeviceAdded(b2);
            l.PairDevices();
            Assert.IsNull(l.Slots[0].Extra);
            Assert.IsTrue(l.TakeBack(b2));
            l.PairDevices();
            Assert.AreSame(b2, l.Slots[1].Device);
        }

        /// <summary>Player 1's shared controller and another one both drop out: either way round, they can be put right.</summary>
        [Test]
        public void TheKeyboardPlayersOwnControllerComesBackToThem()
        {
            Settings.SharedControls = true;
            var kb = Own(InputSystem.AddDevice<Keyboard>("Keys"));
            Gamepad a = Pad("A"), b = Pad("B");
            var l = Playing(kb, b);
            l.Slots[0].Extra = a;
            InputSystem.RemoveDevice(a); InputSystem.RemoveDevice(b);
            l.PairDevices();
            var a2 = Pad("A2");
            l.TakeBack(a2);
            Assert.AreSame(a2, l.Slots[1].Device, "a guess: the one waiting");
            Assert.IsTrue(l.PassOn(a2));
            Assert.AreSame(a2, l.Slots[0].Extra);
            Assert.IsTrue(LocalPlayers.Waiting(l.Slots[1]));
            var b2 = Pad("B2");
            l.TakeBack(b2);
            Assert.AreSame(b2, l.Slots[1].Device);
            Assert.AreSame(a2, l.Slots[0].Extra);
        }
    }
}
