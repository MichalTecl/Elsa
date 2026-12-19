using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Elsa.Common.Utils
{
    public class SingleInstanceBlock
    {
        private static Mutex _mutex = null;

        public static void EnsureSignleInstance(string mutname) 
        {
            if (_mutex != null)
            {
                throw new InvalidOperationException("Mutex already created");
            }

            _mutex = new Mutex(true, mutname, out var thisIsTheSingleInstance);
            if (!thisIsTheSingleInstance)
            {
                _mutex.Dispose();
                _mutex = null;
                throw new InvalidOperationException("Another instance of the application is already running");
            }
        }
    }
}
