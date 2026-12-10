using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;

[assembly: InternalsVisibleTo("SimulationFidelity.Editor.Tests")]

namespace SimulationFidelity
{
    // Per-capture event subscription. Never enables actions or creates/injects devices.
    internal sealed class InteractionInputClock : IDisposable
    {
        private sealed class Edge {public ButtonControl control;public bool down;public double press=double.NaN,release=double.NaN;}
        private readonly Dictionary<string,List<Edge>> controls=new Dictionary<string,List<Edge>>();
        internal InteractionInputClock(IEnumerable<MovementReplay> bindings)
        {
            foreach(var binding in bindings)
            {
                string path=TesterInteractionCapture.ControlPath(binding);if(string.IsNullOrEmpty(path)||controls.ContainsKey(path))continue;
                try {using(var found=InputSystem.FindControls(path))controls[path]=found.OfType<ButtonControl>().Select(c=>new Edge{control=c,down=c.isPressed}).ToList();}
                catch(ArgumentException) { }
            }
            InputSystem.onEvent+=Observe;
        }
        private void Observe(InputEventPtr evt,InputDevice device)
        {
            if(!evt.IsA<StateEvent>()&&!evt.IsA<DeltaStateEvent>())return;
            foreach(var edges in controls.Values)
            foreach(var edge in edges)
            {
                if(edge.control.device!=device || !edge.control.ReadValueFromEvent(evt,out float value))continue;
                float pressPoint=edge.control.pressPoint>0?edge.control.pressPoint:InputSystem.settings.defaultButtonPressPoint;
                bool down=value>= (edge.down?pressPoint*InputSystem.settings.buttonReleaseThreshold:pressPoint);
                if(down!=edge.down){if(down)edge.press=evt.time;else edge.release=evt.time;edge.down=down;}
            }
        }
        internal void Bounds(MovementReplay binding,bool press,double previousPoll,double now,out double earliest,out double latest,out string source)
        {
            earliest=previousPoll;latest=now;source="poll-bounded input and observed effect";
            if(controls.TryGetValue(TesterInteractionCapture.ControlPath(binding)??"",out var edges))
            {
                var times=edges.Select(e=>press?e.press:e.release).Where(t=>InteractionTimingEvidence.Finite(t)&&t>=previousPoll&&t<=now).ToArray();
                if(times.Length>0){earliest=latest=times.Max();source="Input System event timestamp → engine-observed effect";}
            }
        }
        internal bool HasEdge(MovementReplay binding,bool press,double previousPoll,double now)=>
            controls.TryGetValue(TesterInteractionCapture.ControlPath(binding)??"",out var edges) &&
            edges.Any(edge=>{double t=press?edge.press:edge.release;return InteractionTimingEvidence.Finite(t)&&t>previousPoll&&t<=now;});
        public void Dispose()=>InputSystem.onEvent-=Observe;
    }
}
