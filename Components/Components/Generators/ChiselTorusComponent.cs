using Chisel.Core;
using UnityEngine;

namespace Chisel.Components
{
    [ExecuteInEditMode, HelpURL(kDocumentationBaseURL + kNodeTypeName + kDocumentationExtension)]
    [DisallowMultipleComponent, AddComponentMenu("Chisel/" + kNodeTypeName)]
    public sealed class ChiselTorusComponent : ChiselBranchGeneratorComponent<Core.ChiselTorus, ChiselTorusDefinition>
    {
        public const string kNodeTypeName = Core.ChiselTorusDefinition.kNodeTypeName;
        public override string ChiselNodeTypeName { get { return kNodeTypeName; } }

        // its number of parts depends on its settings
        public override bool HasMaterialPresets => false;

        // its segments show all around the tube, its flat top and bottom too
        public override bool OutlinesBrushEdges => true;

        #region Properties
        // stretched along z to OuterDiameterZ; not elliptical it is round, as deep as it is wide
        public bool IsElliptical
        {
            get { return definition.settings.isElliptical; }
            set { if (definition.settings.isElliptical == value) return; definition.settings.isElliptical = value; OnValidateState(); }
        }

        // its width; its depth too when it isn't elliptical
        public float OuterDiameter
        {
            get { return definition.settings.outerDiameter; }
            set { if (definition.settings.outerDiameter == value) return; definition.settings.outerDiameter = value; OnValidateState(); }
        }

        // its depth, when it is elliptical
        public float OuterDiameterZ
        {
            get { return definition.settings.outerDiameterZ; }
            set { if (definition.settings.outerDiameterZ == value) return; definition.settings.outerDiameterZ = value; OnValidateState(); }
        }

        // the diameter of its hole, along x when it is elliptical: the outer diameter less the tube's width on both sides
        public float InnerDiameter
        {
            get { return definition.settings.InnerDiameter; }
            set { if (definition.settings.InnerDiameter == value) return; definition.settings.InnerDiameter = value; OnValidateState(); }
        }

        public float TubeWidth
        {
            get { return definition.settings.tubeWidth; }
            set { if (definition.settings.tubeWidth == value) return; definition.settings.tubeWidth = value; OnValidateState(); }
        }

        // the width of its tube along z, when it is elliptical
        public float TubeWidthZ
        {
            get { return definition.settings.tubeWidthZ; }
            set { if (definition.settings.tubeWidthZ == value) return; definition.settings.tubeWidthZ = value; OnValidateState(); }
        }

        // added to its width: the straight sides at its front and back
        public float StraightLengthX
        {
            get { return definition.settings.straightLengthX; }
            set { if (definition.settings.straightLengthX == value) return; definition.settings.straightLengthX = value; OnValidateState(); }
        }

        // added to its depth: the straight sides at its left and right
        public float StraightLengthZ
        {
            get { return definition.settings.straightLengthZ; }
            set { if (definition.settings.straightLengthZ == value) return; definition.settings.straightLengthZ = value; OnValidateState(); }
        }

        // starting on a straight side, how much of it it has
        public float StartStraight
        {
            get { return definition.settings.startStraight; }
            set { if (definition.settings.startStraight == value) return; definition.settings.startStraight = value; OnValidateState(); }
        }

        // ending on a straight side, how much of it it has
        public float EndStraight
        {
            get { return definition.settings.endStraight; }
            set { if (definition.settings.endStraight == value) return; definition.settings.endStraight = value; OnValidateState(); }
        }

        public float TubeHeight
        {
            get { return definition.settings.tubeHeight; }
            set { if (definition.settings.tubeHeight == value) return; definition.settings.tubeHeight = value; OnValidateState(); }
        }

        // the height of its middle
        public float OffsetY
        {
            get { return definition.settings.offsetY; }
            set { if (definition.settings.offsetY == value) return; definition.settings.offsetY = value; OnValidateState(); }
        }

        public float TubeRotation
        {
            get { return definition.settings.tubeRotation; }
            set { if (definition.settings.tubeRotation == value) return; definition.settings.tubeRotation = value; OnValidateState(); }
        }

        public float StartAngle
        {
            get { return definition.settings.startAngle; }
            set { if (definition.settings.startAngle == value) return; definition.settings.startAngle = value; OnValidateState(); }
        }

        public float TotalAngle
        {
            get { return definition.settings.totalAngle; }
            set { if (definition.settings.totalAngle == value) return; definition.settings.totalAngle = value; OnValidateState(); }
        }

        public int HorizontalSegments
        {
            get { return definition.settings.horizontalSegments; }
            set { if (definition.settings.horizontalSegments == value) return; definition.settings.horizontalSegments = value; OnValidateState(); }
        }

        public int VerticalSegments
        {
            get { return definition.settings.verticalSegments; }
            set { if (definition.settings.verticalSegments == value) return; definition.settings.verticalSegments = value; OnValidateState(); }
        }

        public bool FitCircle
        {
            get { return definition.settings.fitCircle; }
            set { if (definition.settings.fitCircle == value) return; definition.settings.fitCircle = value; OnValidateState(); }
        }

        public TorusMaterialLayout MaterialLayout
        {
            get { return definition.settings.materialLayout; }
            set { if (definition.settings.materialLayout == value) return; definition.settings.materialLayout = value; OnValidateState(); }
        }

        // Whether the faces of its tube are smoothed where they meet, round the ring, round the tube, or both (Mixed when
        // their surfaces' smoothing groups are set by hand)
        public Smoothing RoundTheRingSmoothing
        {
            get { return definition.settings.RoundTheRing(SmoothingSurfaces); }
            set { SetSmoothing(surfaces => definition.settings.SetRoundTheRing(surfaces, value)); }
        }

        public Smoothing RoundTheTubeSmoothing
        {
            get { return definition.settings.RoundTheTube(SmoothingSurfaces); }
            set { SetSmoothing(surfaces => definition.settings.SetRoundTheTube(surfaces, value)); }
        }

        public Smoothing Smoothing
        {
            get { return definition.settings.Tube(SmoothingSurfaces); }
            set { SetSmoothing(surfaces => definition.settings.SetTube(surfaces, value)); }
        }
        #endregion
    }
}
