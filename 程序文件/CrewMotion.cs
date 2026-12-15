using System;
using System.Windows.Media.Media3D;

// Per-instance attention and posture. The two views can react independently.
internal sealed class CrewMotion
{
    private readonly double energy, cant, tempo;
    private double previous=-1, previousIdle, returned=-20, hoverSince=-1, greeted=-20;
    private bool interrupted;
    internal readonly string Name;
    internal bool HandsBusy, Napping;
    internal double Walk, Step, Facing, Excursion, Stride, Twist, Bank;
    private double braking, lastStride;
    internal double WalkPose { get; private set; }
    private double lastWalk, relaxation;
    internal double ArmLength, Shoulder;
    internal bool Talking;
    internal double MouthOpen;
    private double walkStart=double.NaN, returningAt, returnDistance, returnFacing;
    private double stateTime=-1, lastIdle, happyUntil, greetAt=double.NegativeInfinity, peerSide;
    private bool touched,interactive;
    private readonly Random rhythmChoice=new Random();
    private double idleVariation;
    internal double Energy=.86, Affinity, Curiosity;
    internal bool Drowsy;
    internal Mood Feeling;
    internal void Greet(double now,double side)
    {
        greetAt=now;
        peerSide=side;
    }
    internal void Encourage(double now)
    {
        Affinity=Math.Min(1,Affinity+.085);
        happyUntil=now+3+Affinity*2;
    }

    // Session-only state. No key names, mouse history or conversation are retained.
    internal Mood Respond(double now,int mode,double idle,Mood chosen,int hour)
    {
        double dt=stateTime<0?0:Math.Max(0,Math.Min(1,now-stateTime));
        stateTime=now;
        bool night=hour>=23 || hour<7;
        if(mode==2 && (!interactive || (idle<.5 && lastIdle>=.5)))
            idleVariation=rhythmChoice.NextDouble()*3.6-1.8;
        interactive=mode==2;
        Energy=Math.Max(0,Math.Min(1,Energy+dt*(mode==3?1.0/90:idle>20?1.0/300:night?-1.0/1100:-1.0/1800)));
        bool interested=HoverX.HasValue && idle<7;
        Curiosity+=((interested?1:.0)-Curiosity)*(1-Math.Exp(-dt*(interested?3:.5)));
        if(Pat>.05 && !touched) Encourage(now);
        touched=Pat>.05;
        if(lastIdle>30 && idle<.5) happyUntil=now+2.6+Affinity;
        lastIdle=idle;
        Drowsy=mode==2 && chosen==Mood.Neutral && !Talking && idle>(night?65:100)+Energy*25;
        if(mode!=2 || idle<.15 || Talking) greetAt=double.NegativeInfinity;
        Feeling=mode==3 || Drowsy?Mood.Sleepy:chosen;
        if(mode==2 && chosen==Mood.Neutral && !Drowsy)
        {
            if(now<happyUntil || now>=greetAt && now-greetAt<2.5) Feeling=Mood.Happy;
            else if(Energy<.25 && idle>5) Feeling=Mood.Sleepy;
            else if(Curiosity>.85 && Affinity>.25) Feeling=Mood.Shy;
        }
        return Feeling;
    }
    internal bool Returning { get { return returnDistance>0; } }
    internal readonly Capture Clip=new Capture();
    private double walkPhase;

    internal void Travel(double now,int mode,double idle)
    {
        Napping=mode==3 || (mode==2 && Drowsy);
        bool go=mode==1 && idle>2.5 && !HandsBusy && !HoverX.HasValue;
        // Give the hands back to input immediately. Ease the window and torso home separately.
        if(!go && mode==1 && !double.IsNaN(walkStart) && Excursion>0)
        {
            returningAt=now;
            returnDistance=Excursion;
            returnFacing=Facing;
            lastWalk=Walk;
            lastStride=Stride;
        }
        if(mode!=1 || go) returnDistance=0;
        if(!go) walkStart=double.NaN;
        if(go && double.IsNaN(walkStart)) walkStart=now;
        double age=go ? (now-walkStart)%21 : 0;
        Walk=Ease(age/.38)*Ease((7.6-age)/.38);
        double turn=Ease((age-3.35)/.90);
        Facing=Walk*(1-2*turn);
        Excursion=age<7.6 ? Math.Sin(Math.PI*age/7.6) : 0;
        Step=age*Math.PI*2*(1.05+.15*energy);
        WalkPose=Stride=Walk;
        LookAhead=0;
        if(!Animal && Walk>0)
        {
            walkPhase=.053+.91*age/7.6;
            Clip.Sample(Capture.Take.Walk,walkPhase,Walk);
            Excursion=Clip.Distance*Walk;
            Facing=Clip.Facing*Walk;
            LookAhead=-Pulse(age-2.94,1.08)+.72*Pulse(age-6.94,.66);
        }
        if(Returning)
        {
            double remain=1-Ease((now-returningAt)/(.21+.30*returnDistance));
            Excursion=returnDistance*remain;
            Facing=returnFacing*remain;
            if(!Animal)
            {
                double settle=1-Ease((now-returningAt)/.225);
                Stride=lastStride*settle;
                WalkPose=lastWalk*settle;
                Clip.Sample(Capture.Take.Walk,walkPhase,Stride);
            }
            if(remain==0) returnDistance=0;
        }
        MouthOpen=Talking ? .5-.5*Math.Cos(now*19) : 0;
    }
    internal double Signature, Pat, KeyLift, MouseLift;
    internal double? LastHover;
    private double travel,lastPat=-10;
    private double focus, lastKeyX, turn, pitch;
    internal double Roll, Lean, Shift, Wave, WaveSwing, Drift, Flutter;
    internal const double WalkYaw=53;
    internal double Support, LookAhead, RouteScale=1;
    private double balance, shoulder, glance, runTime;
    private double lag,velocity, hairPosition,hairVelocity,tailPosition,tailVelocity;
    internal double Hair, Tail;
    internal bool Closed;
    internal double? HoverX;
    internal bool Small { get; private set; }
    internal bool Animal { get { return Name=="dog" || Name=="cat"; } }
    internal bool Custom { get { return Animal || Name=="人形"; } }
    internal double Wag;

    internal CrewMotion(string name)
    {
        Name=name;
        Small=name=="乔巴" || Animal;
        energy=Small?1.15:name=="五档路飞"?1.22:name=="索隆"?.63:name=="罗宾"?.71:name=="娜美"?1.04:.91;
        cant=name=="罗宾" || name=="山治" || Small ? -1 : 1;
        tempo=.72+.28*energy;
    }

    internal Point3D RecordedHand(int side)
    {
        int sign=side==0?-1:1;
        var v=Clip.Wrist(side);
        if(Clip.Current==Capture.Take.Walk)
        {
            v.X=sign*Math.Max(Small?.24:.14,Math.Abs(v.X)*.86);
            v.Y*=.96;
            v.Z=1.14*v.Z+.048;
        }
        else if(Clip.Current==Capture.Take.Stretch)
        {
            v.X*=.76;
            v.Y+=.10;
            v.Z=Math.Max(.10,v.Z);
        }
        if(v.Length>.97) v*=.97/v.Length;
        return new Point3D(sign*Shoulder+Clip.Offset,.285+Clip.Height,.035)+ArmLength*v;
    }

    internal void PoseHands(double time,ref Point3D key,ref Point3D mouse)
    {
        KeyLift=MouseLift=0;
        if(Walk>0 || Napping)
        {
            double amount=Napping?1:Walk;
            double swing;
            double x=Shoulder+(Small?.32:.19);
            double y;
            if(Animal)
            {
                swing=Napping?0:ArmLength*.22*Math.Sin(Step);
                x=.42;
                y=-1.09;
                double lift=Napping?0:.16*Math.Max(0,Math.Cos(Step));
                key+=amount*(new Point3D(x,y+lift,.57+swing)-key);
                mouse+=amount*(new Point3D(-x,y+(Napping?0:.16*Math.Max(0,-Math.Cos(Step))),.57-swing)-mouse);
                MouseLift=KeyLift=.05*amount;
                return;
            }
            var right=Napping?new Point3D(x,.285-ArmLength*.9,.14):RecordedHand(1);
            var left=Napping?new Point3D(-x,right.Y,.14):RecordedHand(0);
            key+=amount*(right-key);
            mouse+=amount*(left-mouse);
            MouseLift=KeyLift=-1.04*amount;
            return;
        }
        if(!Animal && !HandsBusy)
        {
            // Unweight the resting hand between sentences, keeping the mouse planted.
            double rest=relaxation*(1-Wave)*(1-Signature)*(1-focus);
            double phase=time*tempo;
            key+=rest*new Vector3D(.052*Math.Sin(phase*1.3),.026*Math.Sin(phase*1.89-.58),
                                    .043*Math.Cos(phase*1.08));
            KeyLift=-.09*rest;
        }
        if(Signature<=0) return;
        double beat=Math.Sin(time*5);
        var target=key;
        var other=mouse;
        switch(Name)
        {
            case "dog": case "cat":
                target=new Point3D(.63,.52+.09*beat,.89);
                KeyLift=1.62;
                break;
            case "人形":
                target=new Point3D(.38,.43+.025*beat,.44);
                KeyLift=1.66;
                break;
            case "五档路飞": // Laugh, one hand on the belly, the other at the hip.
                target=new Point3D(.12+.09*beat,-.26+.05*Math.Cos(time*5),.49);
                other=new Point3D(-.52,-.36,.24);
                KeyLift=.48; break;
            case "索隆":
                target=new Point3D(-.27,.03,.62);
                other=new Point3D(.30,-.15,.51);
                KeyLift=.48; MouseLift=.36; break;
            case "山治":
                target=new Point3D(.09,.13+.065*beat,.41);
                KeyLift=1.51; break;
            case "娜美":
                target=new Point3D(.37+.055*beat,.65+.12*beat,.27);
                KeyLift=1.92; break;
            case "乔巴":
                target=new Point3D(.60+.04*beat,.63+.07*beat,1.02);
                other=new Point3D(-.60+.04*beat,.63-.07*beat,1.02);
                KeyLift=MouseLift=1.95; break;
            case "罗宾":
                target=new Point3D(.09,.37,.47);
                KeyLift=1.94; break;
        }
        key+=Signature*(target-key);
        mouse+=Signature*(other-mouse);
        KeyLift*=Signature;
        MouseLift*=Signature;
    }

    private static double Ease(double x)
    {
        x=Math.Max(0,Math.Min(1,x));
        return x*x*(3-2*x);
    }

    private static double Pulse(double age,double duration)
    {
        return Ease(age/(duration*.28))*Ease((duration-age)/(duration*.33));
    }

    internal void Update(double t,double idle,double age,Point3D key,Point3D pointer,
        double click,double scroll,double stretch,double yawn,Mood mood,ref double bob,out double yaw,out double nod)
    {
        double dt=previous<0 || t<previous ? .04 : Math.Min(.15,t-previous);
        previous=t;
        if(previousIdle>6 && idle<.25) returned=t;
        previousIdle=idle;

        // Wait for a deliberate hover. A new input always gets the hand back.
        bool nearby=HoverX.HasValue;
        if(!nearby) hoverSince=-1;
        else if(hoverSince<0) hoverSince=t;
        double hello=hoverSince<0 ? -1 : t-hoverSince-.48;
        bool busy=HandsBusy || age<.5 || stretch+yawn>0 || Walk>0 || Napping;
        travel=nearby && LastHover.HasValue && !busy ?
            travel*Math.Exp(-dt*1.8)+Math.Min(.35,Math.Abs(HoverX.Value-LastHover.Value)) : 0;
        LastHover=HoverX;
        if(travel>.82 && t-lastPat>3)
        {
            lastPat=t;
            travel=0;
        }
        if(busy) lastPat=-10;
        Pat=Pulse(t-lastPat,1.48);
        if(busy || Pat>0) interrupted=true;
        if(!busy && Pat==0 && hello>=0 && hello<.6 && greeted<hoverSince && hoverSince-greeted>5)
        {
            greeted=t;
            interrupted=false;
        }
        double waveTime=(t-greeted)*tempo;
        Wave=interrupted ? 0 : Pulse(waveTime,1.62);
        double exchange=t-greetAt;
        if(!busy && exchange>=0 && exchange<2.1) Wave=Math.Max(Wave,Pulse(exchange,2.1));
        WaveSwing=Wave*energy*Math.Sin((6+5*energy)*(exchange>=0 && exchange<2.1?exchange:waveTime));
        if(!Animal && WalkPose==0)
        {
            if(Wave>0)
            {
                double phaseTime=exchange>=0 && exchange<2.1?exchange/2.1:waveTime/1.62;
                Clip.Sample(Capture.Take.Wave,.065+.57*phaseTime,Wave);
                WaveSwing=Wave*Clip.WaveSwing*1.54;
            }
            else if(stretch>0)
                Clip.Sample(Capture.Take.Stretch,.215+.50*((idle%97-18)/3.75),stretch);
            else
            {
                double u=(t/7.8)%1;
                double weight=Ease(u/.09)*Ease((1-u)/.09)*(Napping?0:1-.66*focus);
                Clip.Sample(Capture.Take.Wait,u,weight);
            }
        }
        if(age<.31) lastKeyX=key.X;
        double work=1-Ease((age-.32)/.64);
        focus+=(work-focus)*(1-Math.Exp(-dt*(work>focus?9:3)));
        double rhythm=t*tempo;
        double breath=Math.Sin(rhythm*1.89+.23*Math.Sin(.73*rhythm));
        double relax=Ease((idle-1.2)/2.8)*(1-stretch)*(1-yawn);
        if(!Animal)
        {
            relaxation+=(relax-relaxation)*(1-Math.Exp(-dt*8));
            relax=relaxation;
        }
        double scan=relax*(Pulse(idle*tempo%29-4,2.5)-Pulse(idle*tempo%29-10,3.6));
        double wake=Pulse(t-returned,.62);
        double phase=(idle+(interactive?idleVariation:0))%97;
        Signature=busy || nearby || Wave+Pat>0 ? 0 :
            Pulse(phase-6.5,3.5)+Pulse(phase-47-3*energy,4.3)+Pulse(phase-75,3.8);
        double dx=pointer.X+1.02;
        runTime=age<.38?runTime+dt:0;
        double reading=Pulse((runTime*tempo)%3.7-.62,1.48);
        double target=focus*(lastKeyX*12)+dx*47*(1-focus)+scan*15*cant;
        if(!Animal)
        {
            // The gaze starts a turn. The sternum and load-bearing hip follow at different speeds.
            glance+=(LookAhead*24-glance)*(1-Math.Exp(-dt*15));
            target+=glance;
            double pause=Pulse(idle-1.1,4.6)-Pulse(idle-10.3,6.4);
            double load=focus*.42+dx*1.6-.32+cant*.63*pause-.54*Wave+.59*Signature-.42*reading;
            load*=1-Math.Max(WalkPose,Napping?1:stretch);
            balance+=(load-balance)*(1-Math.Exp(-dt*3.2));
            Support+=(balance-Support)*(1-Math.Exp(-dt*5.2));
            shoulder+=(Wave-shoulder)*(1-Math.Exp(-dt*9));
            target+=6*Support;
        }
        double down=focus*22+Math.Abs(scroll)*9+click*4-10*wake+relax*(6+3*breath);
        if(!Animal)
        {
            down+=focus*(10-33*reading);
            target+=reading*(cant*6-target*.68);
        }
        bool watching=nearby && hello<3 && !busy;
        if(watching)
        {
            target=HoverX.Value*18;
            down=-9+Wave*5+Pulse(hello-.3,.45)*12/energy;
        }
        if(exchange>=0 && exchange<2.5 && !busy)
        {
            target=peerSide*28;
            down=-7+10*Math.Sin(exchange*6);
        }
        double tip=cant*energy*(watching?9:scan*6+relax*1.6*breath)-dx*14;
        switch(mood)
        {
            case Mood.Happy: down-=7; tip+=4*Math.Sin(rhythm*3); break;
            case Mood.Shy: down+=12; target+=cant*12; tip+=cant*6; break;
            case Mood.Angry: down+=7; target*=.7; break;
            case Mood.Sad: down+=17; tip-=cant*6; break;
            case Mood.Sleepy: down+=15+7*breath; tip+=cant*9; break;
        }
        tip+=Signature*(Name=="罗宾"?-11:Name=="娜美"?9:Small?12*breath:0);
        down+=Signature*(Name=="五档路飞"?-23:Name=="索隆"?12:Name=="山治"?10:-3);
        tip+=Pat*13*Math.Sin((t-lastPat)*6);
        down-=Pat*10;
        double follow=1-Math.Exp(-dt*8);
        turn+=(target-turn)*follow;
        pitch+=(down-pitch)*follow;
        if(!Animal)
        {
            double reach=focus*(lastKeyX-.46);
            double weight=Clip.Offset*6;
            double rotate=-reach*10+dx*23-7*shoulder+Clip.Twist*.85+4*Support+.33*glance;
            Twist+=(rotate-Twist)*(1-Math.Exp(-dt*10));
            Bank+=(.54*Clip.Tilt-reach*4-dx*8+shoulder*6-3.7*weight+Support*5-Bank)*(1-Math.Exp(-dt*9));
            tip-=Bank*.65;
        }
        Roll+=(tip-Roll)*(1-Math.Exp(-dt*5));
        Shift+=((.042*energy*Math.Sin(rhythm*.94)+turn*.003)*(1-stretch)-Shift)*(1-Math.Exp(-dt*3));
        double followWork=Animal?0:2.8+2.7*focus+4*Stride+.7*Clip.Lean-5*shoulder-4*Signature-5*reading;
        Lean+=(focus*(Small?2:6)+click*1.6-3*stretch-2*Wave+followWork-Lean)*(1-Math.Exp(-dt*4));
        // Damped follow-through at the hem or tips. Integrate in small steps even at low FPS.
        double drive=Shift+.007*turn-.004*Roll+.006*Twist+(Animal?0:Clip.Offset);
        double hairDrive=.005*turn+.003*Roll+.003*Twist+.06*Facing;
        double tailDrive=.005*Clip.HipTurn+.025*Facing+.15*Stride;
        for(double left=dt;left>0;left-=.016)
        {
            double step=Math.Min(left,.016);
            velocity+=((drive-lag)*87-velocity*10)*step;
            lag+=velocity*step;
            if(Name=="五档路飞")
            {
                hairVelocity+=((hairDrive-hairPosition)*158-15*hairVelocity)*step;
                hairPosition+=hairVelocity*step;
                tailVelocity+=((tailDrive-tailPosition)*48-7*tailVelocity)*step;
                tailPosition+=tailVelocity*step;
            }
        }
        Hair=Math.Max(-.055,Math.Min(.055,hairPosition-hairDrive));
        Tail=Math.Max(-.14,Math.Min(.29,tailPosition-tailDrive+.065*Math.Sin(2.6*rhythm)));
        Drift=(lag-drive)*.92+.036*Math.Sin(2.54*rhythm);
        Flutter=.054*Math.Sin(3.15*rhythm)+.44*Drift;
        yaw=turn;
        nod=pitch*(Small?.52:1)-stretch*17-yawn*12+breath*2;
        bob=energy*(.033*breath+.009*Math.Sin(3.6*rhythm)+.065*wake+.04*Wave)
            -.05*relax+.072*stretch+.024*yawn;
        if(mood==Mood.Happy) bob+=.055*Math.Abs(Math.Sin(rhythm*4));
        if(mood==Mood.Sad || mood==Mood.Sleepy) bob-=.065;
        if(Name=="五档路飞" || Small) bob+=Signature*.095*Math.Abs(Math.Sin(7*t));
        if(!Animal)
        {
            braking+=(Walk-braking)*(1-Math.Exp(-dt*14));
            bob+=Clip.Height*2.3-.068*Math.Abs(Support)-.047*focus;
            nod+=Clip.Nod*.70-Lean*.68;
            nod+=braking*(Small?17:28);
            yaw+=Clip.Look*(WalkPose>0?.35:.51)-.69*Twist;
            if((Name=="五档路飞" || Name=="人形") && WalkPose>0)
            {
                // During locomotion the captured pelvis, not desk breathing, leads the spine.
                bob+=WalkPose*(2.85*Clip.Height-.024-bob);
                nod+=WalkPose*(29+Clip.Nod*.63-Lean*.57-nod);
                yaw+=WalkPose*(glance+.56*Clip.Look-.72*Twist-yaw);
            }
        }
        else if(Walk>0)
        {
            bob+=Walk*.066*Math.Abs(Math.Sin(Step));
            nod+=Walk*(Small?15:23);
            yaw+=Walk*6*Math.Sin(Step);
            Roll+=Walk*1.2*Math.Sin(Step)*follow;
        }
        if(Animal)
        {
            double excited=Math.Max(Pat,Math.Max(Wave,Math.Max(wake,focus)));
            Wag=Napping?0:(.29+.55*excited+(mood==Mood.Happy?.16:0))*Math.Sin(t*(Name=="cat"?3.8:6.8));
            Roll+=Signature*7*follow;
        }
        if(Napping)
        {
            nod=(Small?21:40)+3*Math.Sin(t*1.55);
            bob-=.12+.025*Math.Cos(t*1.55);
            Roll+=(-8*cant-Roll)*follow;
        }
        // Stagger the intervals, including an occasional double blink.
        double b=rhythm%17.8;
        Closed=Napping || (b>=2.6 && b<2.74) || (b>=7.3 && b<7.43) ||
            (b>=10.7 && b<10.85) || (b>=11.01 && b<11.12) ||
            (b>=15.8 && b<15.93) || yawn>.57 || Pat>.28 ||
            (Signature>.68 && (Name=="五档路飞" || Name=="索隆" || Small));
    }
}
