using System;
using System.Windows.Media.Media3D;

internal sealed partial class WorkRig
{
    private static readonly Material Skin=PetModel.ColorMaterial(255,191,143),
        Shade=PetModel.ColorMaterial(206,118,83), Hair=PetModel.ColorMaterial(34,32,60),
        Lock=PetModel.ColorMaterial(54,48,84), Shine=PetModel.ColorMaterial(93,86,133),
        Jacket=PetModel.ColorMaterial(247,139,32), Band=PetModel.ColorMaterial(146,63,32),
        Tee=PetModel.ColorMaterial(255,242,212), Sea=PetModel.ColorMaterial(22,136,146),
        Jean=PetModel.ColorMaterial(44,64,94), Blush=PetModel.ColorMaterial(254,135,111);

    private void DressHuman()
    {
        // Seated pose, hood over the shoulders and folded knees.
        Part(body,Jean,0,-.565,-.103,.424,.238,.292);
        Part(body,Jacket,0,-.206,-.082,.49,.509,.333);
        Part(body,Band,0,-.504,-.075,.422,.129,.307);
        Part(body,Tee,0,-.079,.168,.195,.283,.095);
        Part(body,Skin,0,.18,-.007,.193,.248,.191);
        Part(body,Band,0,.046,-.279,.505,.287,.328);
        Part(body,Jacket,0,.107,-.32,.496,.237,.31);
        Part(body,Ink,0,-.35,.206,.016,.169,.024);
        Part(body,White,0,-.22,.244,.027,.052,.022);
        for(int s=-1;s<=1;s+=2)
        {
            Part(body,Jacket,s*.302,-.16,.095,.178,.34,.184,s*12);
            Part(body,Jacket,s*.325,.063,-.033,.257,.168,.346,s*16);
            Part(body,Band,s*.44,-.065,-.033,.171,.184,.181);
            Part(body,Jacket,s*.457,-.063,-.025,.174,.176,.185);
            Part(body,Tee,s*.194,-.13,.273,.015,.155,.015,s*6);
            Part(body,Ink,s*.21,-.269,.27,.023,.034,.02);
            Part(body,Jean,s*.249,-.616,.151,.209,.201,.372);
            Part(body,Jean,s*.263,-.833,.337,.177,.33,.151);
            Part(body,Tee,s*.27,-1.038,.426,.185,.136,.244);
            Part(body,Sea,s*.268,-1.077,.442,.197,.102,.257);
            Part(body,Tee,s*.268,-1.145,.437,.202,.062,.267);
            Part(body,Tee,s*.27,-1.012,.61,.135,.055,.08);
        }

        // A short indigo bob, asymmetric swept fringe, padded headphones.
        Part(head,Hair,0,.74,-.148,.698,.73,.631);
        Part(head,Lock,.358,1.263,-.376,.32,.315,.295);
        Part(head,Hair,.401,1.312,-.372,.295,.281,.296);
        Part(head,Sea,.32,1.127,-.255,.286,.099,.206,17);
        Part(head,Skin,0,.673,.036,.593,.59,.559);
        Part(head,Skin,0,.492,.154,.513,.374,.446);
        Part(head,Shade,0,.485,.601,.041,.021,.018);
        Part(head,Skin,0,.511,.602,.052,.037,.028);
        FaceControls(.37,.592,.61,.563,.48,.497,.222);
        var eyesGroup=new Model3DGroup { Transform=eyes };
        eyes.CenterY=.619;
        head.Children.Add(eyesGroup);
        for(int s=-1;s<=1;s+=2)
        {
            Part(head,Hair,s*.55,.64,-.113,.17,.52,.43,-s*11);
            Part(head,Lock,s*.534,.707,.181,.125,.405,.202,s*9);
            Part(head,Skin,s*.565,.54,.079,.094,.134,.089);

            Part(eyesGroup,Tee,s*.222,.610,.563,.11,.097,.046);
            Part(eyesGroup,Hair,s*.216,.62,.591,.081,.109,.04);
            Part(eyesGroup,Sea,s*.216,.598,.614,.066,.078,.024);
            Part(eyesGroup,Black,s*.215,.631,.635,.041,.058,.016);
            Part(eyesGroup,Tee,s*.215-.021,.661,.65,.023,.024,.012);
            Part(eyesGroup,Hair,s*.24,.704,.613,.124,.02,.022,s*6);
            Part(head,Ink,s*.655,.713,-.014,.108,.258,.255);
            Part(head,Sea,s*.723,.721,-.014,.117,.228,.228);
            Part(head,Tee,s*.795,.722,-.014,.07,.17,.168);
            Part(head,Sea,s*.85,.722,-.014,.03,.101,.1);
            Part(head,Ice,s*.869,.722,-.014,.02,.056,.054);
            Part(head,Ink,s*.611,1.026,-.101,.061,.308,.073,s*26);
        }
        Part(head,Hair,0,1.143,-.039,.61,.331,.522);
        Part(head,Hair,-.18,1.049,.343,.45,.235,.243,29);
        Part(head,Lock,-.317,1.07,.395,.366,.151,.197,41);
        Part(head,Hair,.315,1.021,.323,.342,.205,.239,-41);
        Part(head,Lock,.058,1.071,.502,.248,.109,.112,47);
        Part(head,Shine,-.326,1.115,.591,.074,.013,.015,37);
        Part(head,Shine,-.217,1.19,.565,.026,.011,.016,34);
        Part(head,Tee,.414,.928,.571,.084,.019,.029,42);
        Part(head,Orange,.46,.865,.55,.071,.018,.022,42);
    }

    private static void DressArms(Model3DGroup root,int side,Transform3D upper,Transform3D lower,
                                  Transform3D elbow,Transform3D palm,Transform3D index,Transform3D middle,bool scholar)
    {
        var sleeve=new Model3DGroup {Transform=upper};
        var cuff=new Model3DGroup {Transform=lower};
        var joint=new Model3DGroup {Transform=elbow};
        var glove=new Model3DGroup {Transform=palm};
        root.Children.Add(sleeve);
        root.Children.Add(cuff);
        root.Children.Add(joint);
        root.Children.Add(glove);
        if(scholar)
        {
            Part(sleeve,Linen,0,0,.46,.165,.171,.61);
            Part(sleeve,Linen,0,0,.83,.155,.161,.252);
            Part(joint,Linen,0,0,0,.144,.148,.149);
            Part(cuff,Linen,0,0,.16,.147,.15,.326);
            Part(cuff,Trim,0,0,.347,.146,.149,.101);
            Part(cuff,Linen,0,0,.389,.15,.153,.086);
            Part(cuff,Skin,0,0,.639,.111,.106,.367);
            Part(cuff,Skin,0,0,.925,.087,.078,.209);
            if(side>0)
            {
                Part(cuff,Leather,0,0,.849,.106,.098,.091);
                Part(cuff,Gold,0,.085,.849,.066,.032,.096);
                Part(cuff,Ink,0,.109,.849,.054,.016,.078);
            }
        }
        else
        {
        Part(sleeve,Jacket,0,0,.48,.177,.176,.642);
        Part(sleeve,Tee,0,0,.46,.18,.179,.075);
        Part(sleeve,Sea,0,0,.565,.18,.18,.052);
        Part(joint,Jacket,0,0,0,.153,.155,.152);
        Part(cuff,Jacket,0,0,.374,.157,.15,.533);
        Part(cuff,Jacket,0,0,.647,.14,.133,.175);
        Part(cuff,Band,0,0,.798,.113,.114,.107);
        Part(cuff,Skin,0,0,.94,.088,.083,.195);
        }
        Part(glove,Skin,0,0,.03,.137,.079,.135);
        Part(glove,Skin,-side*.125,-.022,.06,.052,.056,.105,side*21);
        Part(glove,Skin,side*.104,-.023,.148,.034,.039,.087);
        Part(glove,Skin,side*.148,-.029,.122,.027,.035,.076);
        for(int j=0;j<2;j++)
        {
            var digit=new Model3DGroup {Transform=j==0 ? index : middle};
            double x=(j==0?-side:side)*.067;
            Part(glove,Skin,x,-.023,.098,.045,.055,.076);
            Part(digit,Skin,x,-.011,.116,.043,.049,.084);
            Part(digit,Skin,x,-.04,.191,.045,.052,.073);
            Part(digit,Tee,x,.008,.209,.024,.007,.027);
            glove.Children.Add(digit);
        }
    }
}
