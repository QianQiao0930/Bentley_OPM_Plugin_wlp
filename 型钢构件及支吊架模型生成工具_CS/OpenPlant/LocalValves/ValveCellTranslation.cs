extern alias MechanicalComponents;

using System;
using System.Runtime.InteropServices;
using Bentley.Building.Mechanical.Components;
using NativeElementDescriptor = MechanicalComponents::Bentley.DgnPlatform.MSElementDescr;

namespace SteelSectionProbe.LocalValves
{
    internal static class ValveCellTranslation
    {
        internal static unsafe ElementHolder CreateTranslated(ElementHolder source, double offsetXMillimeters, out bool descriptorReplaced)
        {
            var duplicate = source.GetElementDescr(true);
            if (duplicate == null)
                throw new InvalidOperationException("无法复制阀门 CEL 的元素描述符。");

            IntPtr descriptor = (IntPtr)duplicate;
            try
            {
                double* transform = stackalloc double[12];
                double* translation = stackalloc double[3] { offsetXMillimeters, 0, 0 };
                mdlTMatrix_getIdentity(transform);
                mdlTMatrix_setTranslation(transform, translation);
                int status = mdlElmdscr_transform(ref descriptor, transform);
                if (status != 0 || descriptor == IntPtr.Zero)
                    throw new InvalidOperationException("阀门 CEL 平移失败，Bentley 状态码：" + status);

                // The native transform can replace the descriptor pointer. Give
                // the resulting descriptor to a fresh holder that takes ownership.
                descriptorReplaced = descriptor != (IntPtr)duplicate;
                var translated = new ElementHolder((NativeElementDescriptor*)descriptor);
                descriptor = IntPtr.Zero;
                return translated;
            }
            finally
            {
                if (descriptor != IntPtr.Zero)
                    mdlElmdscr_freeAll(ref descriptor);
            }
        }

        [DllImport("ustation.dll", ExactSpelling = true)]
        private static extern unsafe void mdlTMatrix_getIdentity(double* transform);

        [DllImport("ustation.dll", ExactSpelling = true)]
        private static extern unsafe void mdlTMatrix_setTranslation(double* transform, double* translation);

        [DllImport("ustation.dll", ExactSpelling = true)]
        private static extern unsafe int mdlElmdscr_transform(ref IntPtr descriptor, double* transform);

        [DllImport("ustation.dll", ExactSpelling = true)]
        private static extern void mdlElmdscr_freeAll(ref IntPtr descriptor);
    }
}
